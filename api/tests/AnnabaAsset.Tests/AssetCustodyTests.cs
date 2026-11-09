using System.Net;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Phase 2: handing assets out and taking them back, the lifecycle table, "my assets" (PRD CUS-*, LCY-*).</summary>
[Collection("db")]
public sealed class AssetCustodyTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "C" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private async Task<TestBrowser> As(string role)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return b;
    }
    private async Task<(TestBrowser b, User u)> Person()
    {
        var u = await _seed.UserAsync(role: "user"); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return (b, u);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    /// <summary>A fresh in-stock asset created by a manager.</summary>
    private async Task<(TestBrowser mgr, Guid id)> NewAsset(string status = "InStock")
    {
        var mgr = await As("asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Cust " + Guid.NewGuid().ToString("N")[..6], codePrefix = Prefix() }));
        var id = await Created(await mgr.Post("/api/assets", new { name = "Projector " + Guid.NewGuid().ToString("N")[..5], categoryId = cat, status, acquisitionCost = 9_000_000m }));
        return (mgr, id);
    }
    private static async Task<JsonElementWrap> Asset(TestBrowser b, Guid id) => new(await (await b.Get($"/api/assets/{id}")).Body());
    private readonly record struct JsonElementWrap(System.Text.Json.JsonElement E)
    {
        public int Version => E.GetProperty("version").GetInt32();
        public string Status => E.GetProperty("status").GetString()!;
        public Guid? Holder => E.TryGetProperty("holderUserId", out var h) && h.ValueKind != System.Text.Json.JsonValueKind.Null ? h.GetGuid() : null;
    }

    [Fact]
    public async Task Handing_out_and_taking_back_updates_status_holder_history_timeline_and_audit()
    {
        var (mgr, id) = await NewAsset(); var (holderB, holder) = await Person();
        var a0 = await Asset(mgr, id); Assert.Equal("InStock", a0.Status); Assert.Null(a0.Holder);

        var res = await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = holder.Id, condition = "Good", note = "For the new hire", version = a0.Version });
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var a1 = await Asset(mgr, id); Assert.Equal("InUse", a1.Status); Assert.Equal(holder.Id, a1.Holder); Assert.Equal("Test User", a1.E.GetProperty("holderName").GetString());

        // the holder sees it under "my assets", without costs, and nobody else does
        var mine = await (await holderB.Get("/api/me/assets")).Body();
        Assert.Single(mine.EnumerateArray()); Assert.Equal(id, mine[0].GetProperty("id").GetGuid()); Assert.False(mine[0].TryGetProperty("acquisitionCost", out _));
        Assert.Empty((await (await mgr.Get("/api/me/assets")).Body()).EnumerateArray());

        var back = await mgr.Post($"/api/assets/{id}/check-in", new { condition = "Good", version = a1.Version });
        Assert.Equal(HttpStatusCode.NoContent, back.StatusCode);
        var a2 = await Asset(mgr, id); Assert.Equal("InStock", a2.Status); Assert.Null(a2.Holder);
        Assert.Empty((await (await holderB.Get("/api/me/assets")).Body()).EnumerateArray());

        var hist = await (await mgr.Get($"/api/assets/{id}/assignments")).Body();
        Assert.Single(hist.EnumerateArray()); Assert.Equal("For the new hire", hist[0].GetProperty("noteOut").GetString()); Assert.Equal("Good", hist[0].GetProperty("conditionIn").GetString());
        Assert.Equal(["checked_in", "checked_out", "created"], (await (await mgr.Get($"/api/assets/{id}/events")).Body()).EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToArray());
        foreach (var action in new[] { "asset.check_out", "asset.check_in" }) Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(x => x.Action == action && x.TargetId == id.ToString()).ToListAsync()));
    }

    [Fact]
    public async Task A_damaged_return_sends_the_asset_to_maintenance()
    {
        var (mgr, id) = await NewAsset(); var (_, holder) = await Person();
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = holder.Id, version = (await Asset(mgr, id)).Version })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/check-in", new { condition = "Damaged", note = "Cracked lens", version = (await Asset(mgr, id)).Version })).StatusCode);
        Assert.Equal("InMaintenance", (await Asset(mgr, id)).Status);
        // while it is in maintenance it cannot be handed out
        var (_, other) = await Person();
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = other.Id, version = (await Asset(mgr, id)).Version })).StatusCode);
    }

    [Fact]
    public async Task Hand_out_rules_one_holder_active_people_only_and_current_version()
    {
        var (mgr, id) = await NewAsset(); var (_, p1) = await Person(); var (_, p2) = await Person();
        var suspended = await _seed.UserAsync(status: UserStatus.Suspended);
        var v = (await Asset(mgr, id)).Version;
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = (Guid?)null, version = v })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = suspended.Id, version = v })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = Guid.NewGuid(), version = v })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p1.Id, condition = "Broken", version = v })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p1.Id, dueDate = "2001-01-01", version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p1.Id, version = v + 5 })).StatusCode); // stale version

        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p1.Id, version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p2.Id, version = (await Asset(mgr, id)).Version })).StatusCode); // already held
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/check-in", new { condition = "Good", version = 0 })).StatusCode); // stale version
        var (m2, id2) = await NewAsset();
        Assert.Equal(HttpStatusCode.Conflict, (await m2.Post($"/api/assets/{id2}/check-in", new { condition = "Good", version = (await Asset(m2, id2)).Version })).StatusCode); // nobody holds it
    }

    [Fact]
    public async Task Parallel_hand_outs_produce_exactly_one_holder()
    {
        var (mgr, id) = await NewAsset(); var v = (await Asset(mgr, id)).Version;
        var people = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Person()));
        var results = await Task.WhenAll(people.Select(p => mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p.u.Id, version = v })));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(results.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(1, await _seed.Db(db => db.AssetAssignments.CountAsync(x => x.AssetId == id && x.ReturnedAt == null)));
    }

    [Fact]
    public async Task Permissions_hand_out_needs_assets_assign_and_the_holder_list_is_not_open_to_everyone()
    {
        var (mgr, id) = await NewAsset(); var (pb, person) = await Person(); var v = (await Asset(mgr, id)).Version;
        Assert.Equal(HttpStatusCode.Forbidden, (await pb.Post($"/api/assets/{id}/check-out", new { holderUserId = person.Id, version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pb.Get("/api/assets/holders")).StatusCode);
        var auditor = await As("security_auditor");
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.Post($"/api/assets/{id}/check-out", new { holderUserId = person.Id, version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.Post($"/api/assets/{id}/status", new { to = "Lost", reason = "x y z" })).StatusCode);

        var cust = await As("asset_custodian");
        var holders = await (await cust.Get($"/api/assets/holders?q={person.Email[..8]}")).Body();
        Assert.Contains(holders.EnumerateArray(), h => h.GetProperty("id").GetGuid() == person.Id);
        Assert.Equal(HttpStatusCode.OK, (await cust.Post($"/api/assets/{id}/check-out", new { holderUserId = person.Id, version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TestBrowser.Create(fx.Factory).Get("/api/me/assets")).StatusCode);
    }

    [Fact]
    public async Task A_held_asset_cannot_be_edited_into_stock_or_archived_away_from_its_holder_unnoticed()
    {
        var (mgr, id) = await NewAsset(); var (_, p) = await Person();
        var v = (await Asset(mgr, id)).Version; var cat = (await Asset(mgr, id)).E.GetProperty("categoryId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p.Id, version = v })).StatusCode);
        var cur = await Asset(mgr, id);
        var bad = await mgr.SendAsync(HttpMethod.Put, $"/api/assets/{id}", new { name = "Renamed", categoryId = cat, status = "InStock", version = cur.Version });
        Assert.Equal((HttpStatusCode)422, bad.StatusCode);
        var ok = await mgr.SendAsync(HttpMethod.Put, $"/api/assets/{id}", new { name = "Renamed", categoryId = cat, status = "InUse", version = cur.Version });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode); Assert.Equal(p.Id, (await Asset(mgr, id)).Holder);
    }

    [Fact]
    public async Task Status_moves_follow_the_lifecycle_table_and_need_a_reason_where_it_matters()
    {
        var (mgr, id) = await NewAsset(); var v0 = (await Asset(mgr, id)).Version;
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/status", new { to = "Lost", version = v0 })).StatusCode);                              // reason required
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/status", new { to = "Nonsense", reason = "whatever", version = v0 })).StatusCode);       // unknown status
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/status", new { to = "Disposed", reason = "whatever", version = v0 })).StatusCode);   // not allowed from stock (comes with finance)
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/status", new { to = "InUse", reason = "whatever", version = v0 })).StatusCode);      // only by handing it out

        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/status", new { to = "InMaintenance", reason = "Fan noise", version = v0 })).StatusCode);
        var next = (await (await mgr.Get($"/api/assets/{id}/next-statuses")).Body()).EnumerateArray().Select(s => s.GetProperty("status").GetString()).ToArray();
        Assert.Contains("InStock", next); Assert.DoesNotContain("InUse", next);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/status", new { to = "InStock", version = (await Asset(mgr, id)).Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/status", new { to = "InStock", version = 1 })).StatusCode);                          // stale version
        Assert.Contains("status_changed", (await (await mgr.Get($"/api/assets/{id}/events")).Body()).EnumerateArray().Select(e => e.GetProperty("type").GetString()));
    }

    [Fact]
    public async Task Reporting_a_held_asset_lost_ends_custody_and_a_found_one_can_return_to_stock()
    {
        var (mgr, id) = await NewAsset(); var (pb, p) = await Person();
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p.Id, version = (await Asset(mgr, id)).Version })).StatusCode);
        // other moves need a check-in first
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/status", new { to = "InMaintenance", reason = "Fan noise", version = (await Asset(mgr, id)).Version })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/status", new { to = "Lost", reason = "Left on a train", version = (await Asset(mgr, id)).Version })).StatusCode);
        var lost = await Asset(mgr, id); Assert.Equal("Lost", lost.Status); Assert.Null(lost.Holder);
        Assert.Empty((await (await pb.Get("/api/me/assets")).Body()).EnumerateArray());
        var hist = await (await mgr.Get($"/api/assets/{id}/assignments")).Body();
        Assert.NotNull(hist[0].GetProperty("returnedAt").GetString()); Assert.Contains("Left on a train", hist[0].GetProperty("noteIn").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = p.Id, version = lost.Version })).StatusCode); // a lost asset can't be handed out

        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/status", new { to = "InStock", version = lost.Version })).StatusCode); // found
        Assert.Equal("InStock", (await Asset(mgr, id)).Status);
    }

    [Fact]
    public async Task Another_organisation_cannot_touch_custody_of_these_assets()
    {
        var (mgr, id) = await NewAsset(); var (_, p) = await Person();
        var other = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = other, Slug = "cu" + other.ToString("N")[..8], Name = "Other", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, other, fx.Clock.UtcNow); return 0; });
        var email = $"cu{Guid.NewGuid():N}@test.local";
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
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Post($"/api/assets/{id}/check-out", new { holderUserId = p.Id, version = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Get($"/api/assets/{id}/assignments")).StatusCode);
        Assert.DoesNotContain((await (await theirs.Get("/api/assets/holders")).Body()).EnumerateArray(), h => h.GetProperty("id").GetGuid() == p.Id); // people of other organisations aren't offered
    }
}
