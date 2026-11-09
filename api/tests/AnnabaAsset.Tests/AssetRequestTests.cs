using System.Net;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Requesting equipment and reporting damaged or lost assets (PRD REQ-001…003, 005).</summary>
[Collection("db")]
public sealed class AssetRequestTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private const string Why = "I need one for the new project starting next week.";
    private static string Prefix() => "R" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private async Task<(TestBrowser b, User u)> As(string role)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return (b, u);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private async Task<(TestBrowser mgr, Guid cat)> Setup()
    {
        var (mgr, _) = await As("asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Req " + Guid.NewGuid().ToString("N")[..6], codePrefix = Prefix() }));
        return (mgr, cat);
    }
    private static async Task<Guid> NewStockAsset(TestBrowser mgr, Guid cat, string name = "Laptop")
        => await Created(await mgr.Post("/api/assets", new { name = name + " " + Guid.NewGuid().ToString("N")[..5], categoryId = cat, status = "InStock" }));
    private static async Task<int> Version(TestBrowser b, Guid id) => (await (await b.Get($"/api/assets/{id}")).Body()).GetProperty("version").GetInt32();
    private static async Task<string> StatusOf(TestBrowser b, Guid id) => (await (await b.Get($"/api/assets/{id}")).Body()).GetProperty("status").GetString()!;

    [Fact]
    public async Task A_request_is_approved_then_fulfilled_by_handing_over_a_matching_asset()
    {
        var (mgr, cat) = await Setup(); var (rb, requester) = await As("user");
        var stock = await NewStockAsset(mgr, cat);

        // anyone can list what to ask for and ask
        Assert.Contains((await (await rb.Get("/api/asset-requests/categories")).Body()).EnumerateArray(), c => c.GetProperty("id").GetGuid() == cat);
        var id = await Created(await rb.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = Why }));
        Assert.Equal("Pending", (await (await rb.Get("/api/asset-requests/mine")).Body())[0].GetProperty("status").GetString());

        // nothing to hand over until it is approved; the requester cannot approve
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/asset-requests/{id}/fulfil", new { assetId = stock })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rb.Post($"/api/asset-requests/{id}/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/asset-requests/{id}/approve", new { note = "Ok" })).StatusCode);
        Assert.Equal("Approved", (await (await rb.Get("/api/asset-requests/mine")).Body())[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/asset-requests/{id}/approve", new { })).StatusCode); // already decided

        // an asset of another kind is refused; the right one is handed over through the normal path
        var (mgr2, otherCat) = await Setup(); var wrong = await NewStockAsset(mgr2, otherCat);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/asset-requests/{id}/fulfil", new { assetId = wrong })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/asset-requests/{id}/fulfil", new { assetId = stock })).StatusCode);
        var mine = (await (await rb.Get("/api/asset-requests/mine")).Body())[0];
        Assert.Equal("Fulfilled", mine.GetProperty("status").GetString()); Assert.False(string.IsNullOrEmpty(mine.GetProperty("fulfilledAssetTag").GetString()));
        Assert.Equal("InUse", await StatusOf(mgr, stock));
        Assert.Single((await (await rb.Get("/api/me/assets")).Body()).EnumerateArray());
        foreach (var action in new[] { "asset_request.create", "asset_request.approve", "asset_request.fulfil", "asset.check_out" }) Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(x => x.Action == action).ToListAsync()));
    }

    [Fact]
    public async Task Validation_and_self_decision_rules()
    {
        var (mgr, cat) = await Setup(); var (rb, _) = await As("user");
        Assert.Equal((HttpStatusCode)422, (await rb.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = "short" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await rb.Post("/api/asset-requests", new { kind = "NewAsset", reason = Why })).StatusCode);                          // no category
        Assert.Equal((HttpStatusCode)422, (await rb.Post("/api/asset-requests", new { kind = "Nonsense", categoryId = cat, reason = Why })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await rb.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = Why, neededBy = "2001-01-01" })).StatusCode);

        // an approver cannot decide their own request
        var own = await Created(await mgr.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = Why }));
        var r = await mgr.Post($"/api/asset-requests/{own}/approve", new { });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("Pending", (await (await mgr.Get("/api/asset-requests/mine")).Body())[0].GetProperty("status").GetString());

        // rejecting and cancelling
        var id = await Created(await rb.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = Why }));
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/asset-requests/{id}/reject", new { note = "No budget" })).StatusCode);
        Assert.Equal("Rejected", (await (await rb.Get("/api/asset-requests/mine")).Body())[0].GetProperty("status").GetString());
        var id2 = await Created(await rb.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = Why }));
        Assert.Equal(HttpStatusCode.NoContent, (await rb.Post($"/api/asset-requests/{id2}/cancel", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await rb.Post($"/api/asset-requests/{id2}/cancel", new { })).StatusCode);

        // the review queue is for approvers only
        Assert.Equal(HttpStatusCode.Forbidden, (await rb.Get("/api/asset-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await rb.Get("/api/asset-requests/pending-count")).StatusCode);
        var list = await (await mgr.Get("/api/asset-requests?status=all")).Body();
        Assert.True(list.GetProperty("total").GetInt32() >= 3);
    }

    [Fact]
    public async Task A_damaged_report_is_for_what_you_hold_and_approving_it_takes_the_asset_back_into_maintenance()
    {
        var (mgr, cat) = await Setup(); var (rb, holder) = await As("user"); var (sb, _) = await As("user");
        var asset = await NewStockAsset(mgr, cat);
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{asset}/check-out", new { holderUserId = holder.Id, version = await Version(mgr, asset) })).StatusCode);

        // someone who does not hold it cannot report it, and sees the same answer as for a missing asset
        Assert.Equal((HttpStatusCode)422, (await sb.Post("/api/asset-requests", new { kind = "ReportDamaged", assetId = asset, reason = Why })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await rb.Post("/api/asset-requests", new { kind = "ReportDamaged", assetId = Guid.NewGuid(), reason = Why })).StatusCode);

        var id = await Created(await rb.Post("/api/asset-requests", new { kind = "ReportDamaged", assetId = asset, reason = "The screen is cracked after a fall." }));
        Assert.Equal(HttpStatusCode.Conflict, (await rb.Post("/api/asset-requests", new { kind = "ReportDamaged", assetId = asset, reason = "Still cracked, reporting again." })).StatusCode); // one open report
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/asset-requests/{id}/approve", new { })).StatusCode);

        Assert.Equal("InMaintenance", await StatusOf(mgr, asset));
        Assert.Empty((await (await rb.Get("/api/me/assets")).Body()).EnumerateArray());
        Assert.Equal("Fulfilled", (await (await rb.Get("/api/asset-requests/mine")).Body())[0].GetProperty("status").GetString());
        var hist = await (await mgr.Get($"/api/assets/{asset}/assignments")).Body();
        Assert.Equal("Damaged", hist[0].GetProperty("conditionIn").GetString()); Assert.Contains("screen is cracked", hist[0].GetProperty("noteIn").GetString());
    }

    [Fact]
    public async Task A_lost_report_marks_the_asset_lost_and_a_report_goes_stale_if_the_asset_moved_on()
    {
        var (mgr, cat) = await Setup(); var (rb, holder) = await As("user");
        var a1 = await NewStockAsset(mgr, cat); var a2 = await NewStockAsset(mgr, cat);
        foreach (var a in new[] { a1, a2 }) Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{a}/check-out", new { holderUserId = holder.Id, version = await Version(mgr, a) })).StatusCode);

        var lost = await Created(await rb.Post("/api/asset-requests", new { kind = "ReportLost", assetId = a1, reason = "Left it in a taxi yesterday." }));
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/asset-requests/{lost}/approve", new { })).StatusCode);
        Assert.Equal("Lost", await StatusOf(mgr, a1));

        // the custodian takes a2 back before the report is decided: approving would act on the wrong person's asset
        var stale = await Created(await rb.Post("/api/asset-requests", new { kind = "ReportDamaged", assetId = a2, reason = "Keyboard keys are sticking badly." }));
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{a2}/check-in", new { condition = "Good", version = await Version(mgr, a2) })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/asset-requests/{stale}/approve", new { })).StatusCode);
        Assert.Equal("InStock", await StatusOf(mgr, a2));
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/asset-requests/{stale}/reject", new { note = "Already returned" })).StatusCode);
    }

    [Fact]
    public async Task Requests_stay_inside_their_organisation()
    {
        var (mgr, cat) = await Setup(); var (rb, _) = await As("user");
        var id = await Created(await rb.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = cat, reason = Why }));
        var other = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = other, Slug = "rq" + other.ToString("N")[..8], Name = "Other", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, other, fx.Clock.UtcNow); return 0; });
        var email = $"rq{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
            var hasher = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>(scope.ServiceProvider);
            var now = fx.Clock.UtcNow; var role = await db.Roles.IgnoreQueryFilters().FirstAsync(r => r.TenantId == other && r.Key == "asset_manager");
            var u = new User { TenantId = other, Email = email, Name = "Other Manager", Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var theirs = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await theirs.LoginAsync(email, Seed.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Post($"/api/asset-requests/{id}/approve", new { })).StatusCode);
        Assert.Equal(0, (await (await theirs.Get("/api/asset-requests?status=all")).Body()).GetProperty("total").GetInt32());
        Assert.DoesNotContain((await (await theirs.Get("/api/asset-requests/categories")).Body()).EnumerateArray(), c => c.GetProperty("id").GetGuid() == cat);
    }
}
