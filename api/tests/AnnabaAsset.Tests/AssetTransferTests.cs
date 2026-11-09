using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Passing an asset from one person to another and the handover receipt that goes with every hand-over (PRD CUS-003, CUS-005).</summary>
[Collection("db")]
public sealed class AssetTransferTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "T" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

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
    private static async Task<int> Version(TestBrowser b, Guid id) => (await (await b.Get($"/api/assets/{id}")).Body()).GetProperty("version").GetInt32();

    private async Task<(TestBrowser mgr, Guid id)> HeldBy(User holder)
    {
        var mgr = await As("asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Tr " + Guid.NewGuid().ToString("N")[..6], codePrefix = Prefix() }));
        var id = await Created(await mgr.Post("/api/assets", new { name = "Laptop " + Guid.NewGuid().ToString("N")[..5], categoryId = cat, serialNo = "SN-" + Guid.NewGuid().ToString("N")[..6] }));
        var res = await mgr.Post($"/api/assets/{id}/check-out", new { holderUserId = holder.Id, condition = "Good", version = await Version(mgr, id) });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (mgr, id);
    }

    [Fact]
    public async Task Transfer_moves_custody_in_one_step_and_keeps_both_receipts()
    {
        var (aB, a) = await Person(); var (bB, b) = await Person();
        var (mgr, id) = await HeldBy(a);

        var res = await mgr.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, condition = "Fair", note = "Moved teams", version = await Version(mgr, id) });
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        var made = await res.Body(); Assert.StartsWith("BA-", made.GetProperty("receiptNo").GetString()); Assert.Equal("Test User", made.GetProperty("transferredFromName").GetString());

        var asset = await (await mgr.Get($"/api/assets/{id}")).Body();
        Assert.Equal(b.Id, asset.GetProperty("holderUserId").GetGuid()); Assert.Equal("InUse", asset.GetProperty("status").GetString());
        Assert.Empty((await (await aB.Get("/api/me/assets")).Body()).EnumerateArray());
        Assert.Single((await (await bB.Get("/api/me/assets")).Body()).EnumerateArray());

        var hist = (await (await mgr.Get($"/api/assets/{id}/assignments")).Body()).EnumerateArray().ToList();
        Assert.Equal(2, hist.Count);
        Assert.Contains("Transferred to", hist[1].GetProperty("noteIn").GetString()); Assert.Equal("Fair", hist[1].GetProperty("conditionIn").GetString());
        Assert.NotEqual(hist[0].GetProperty("receiptNo").GetString(), hist[1].GetProperty("receiptNo").GetString());
        Assert.Contains("transferred", (await (await mgr.Get($"/api/assets/{id}/events")).Body()).EnumerateArray().Select(e => e.GetProperty("type").GetString()));
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(x => x.Action == "asset.transfer" && x.TargetId == id.ToString()).ToListAsync()));
    }

    [Fact]
    public async Task Transfer_can_change_location_and_refuses_bad_targets()
    {
        var (_, a) = await Person(); var (_, b) = await Person();
        var (mgr, id) = await HeldBy(a);
        var loc = await Created(await mgr.Post("/api/locations", new { code = "TR-" + Guid.NewGuid().ToString("N")[..5], name = "Floor " + Guid.NewGuid().ToString("N")[..4] }));

        // the same person, nobody, and a stale version are all refused and change nothing
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/transfer", new { toUserId = a.Id, version = await Version(mgr, id) })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/transfer", new { version = await Version(mgr, id) })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, version = 1 })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, locationId = Guid.NewGuid(), version = await Version(mgr, id) })).StatusCode);

        var ok = await mgr.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, locationId = loc, version = await Version(mgr, id) });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(loc, (await (await mgr.Get($"/api/assets/{id}")).Body()).GetProperty("locationId").GetGuid());
    }

    [Fact]
    public async Task An_asset_nobody_holds_cannot_be_transferred_and_a_plain_user_cannot_transfer()
    {
        var (_, a) = await Person(); var (userB, b) = await Person();
        var (mgr, id) = await HeldBy(a);
        Assert.Equal(HttpStatusCode.Forbidden, (await userB.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, version = await Version(mgr, id) })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/check-in", new { condition = "Good", version = await Version(mgr, id) })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, version = await Version(mgr, id) })).StatusCode);
    }

    [Fact]
    public async Task The_receiver_reads_and_confirms_the_receipt_and_others_cannot()
    {
        var (aB, a) = await Person(); var (otherB, _) = await Person();
        var (mgr, id) = await HeldBy(a);
        var mine = (await (await aB.Get("/api/me/assets")).Body())[0];
        var assignmentId = mine.GetProperty("assignmentId").GetGuid(); Assert.StartsWith("BA-", mine.GetProperty("receiptNo").GetString()); Assert.Equal(JsonValueKindNull, mine.GetProperty("acknowledgedAt").ValueKind);

        var r = await (await aB.Get($"/api/assignments/{assignmentId}/receipt")).Body();
        Assert.Equal("Handover", r.GetProperty("kind").GetString()); Assert.True(r.GetProperty("canAcknowledge").GetBoolean()); Assert.Equal("Test User", r.GetProperty("toName").GetString());
        Assert.Equal(HttpStatusCode.OK, (await mgr.Get($"/api/assignments/{assignmentId}/receipt")).StatusCode); // register managers can read it too
        Assert.Equal(HttpStatusCode.NotFound, (await otherB.Get($"/api/assignments/{assignmentId}/receipt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherB.Post($"/api/assignments/{assignmentId}/acknowledge")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mgr.Post($"/api/assignments/{assignmentId}/acknowledge")).StatusCode); // only the receiver confirms

        Assert.Equal(HttpStatusCode.NoContent, (await aB.Post($"/api/assignments/{assignmentId}/acknowledge")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await aB.Post($"/api/assignments/{assignmentId}/acknowledge")).StatusCode); // confirming again changes nothing
        var after = await (await aB.Get($"/api/assignments/{assignmentId}/receipt")).Body();
        Assert.False(after.GetProperty("canAcknowledge").GetBoolean()); Assert.NotEqual(JsonValueKindNull, after.GetProperty("acknowledgedAt").ValueKind);
        Assert.Single(await _seed.Db(db => db.AssetEvents.Where(e => e.AssetId == id && e.Type == "receipt_confirmed").ToListAsync()));
        Assert.Single(await _seed.Db(db => db.AuditEvents.Where(x => x.Action == "asset.receipt_confirm" && x.TargetId == id.ToString()).ToListAsync()));
    }

    private const System.Text.Json.JsonValueKind JsonValueKindNull = System.Text.Json.JsonValueKind.Null;

    [Fact]
    public async Task Confirming_is_refused_once_the_asset_is_back()
    {
        var (aB, a) = await Person();
        var (mgr, id) = await HeldBy(a);
        var assignmentId = (await (await aB.Get("/api/me/assets")).Body())[0].GetProperty("assignmentId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/check-in", new { condition = "Good", version = await Version(mgr, id) })).StatusCode);
        Assert.Equal((HttpStatusCode)409, (await aB.Post($"/api/assignments/{assignmentId}/acknowledge")).StatusCode);
    }

    [Fact]
    public async Task Changing_the_location_while_transferring_needs_permission_to_edit_assets()
    {
        var (_, a) = await Person(); var (_, b) = await Person();
        var (mgr, id) = await HeldBy(a);
        var loc = await Created(await mgr.Post("/api/locations", new { code = "TX-" + Guid.NewGuid().ToString("N")[..5], name = "Dock " + Guid.NewGuid().ToString("N")[..4] }));
        var tenant = (await _seed.UserAsync(role: "user")).TenantId;
        // a custom role that may hand assets out but not edit them
        var email = $"asn{Guid.NewGuid():N}@test.local"; Guid roleId = default;
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var role = new Role { TenantId = tenant, Key = "as_" + Guid.NewGuid().ToString("N")[..8], Name = "Assigner " + Guid.NewGuid().ToString("N")[..6], CreatedAt = now, UpdatedAt = now };
            foreach (var p in new[] { "assets.read", "assets.assign" }) role.Permissions.Add(new RolePermission { PermissionKey = p, GrantedAt = now });
            db.Roles.Add(role); roleId = role.Id;
            var u = new User { TenantId = tenant, Email = email, Name = "Assigner", Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { Role = role, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        _ = roleId;
        var assigner = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await assigner.LoginAsync(email, Seed.Password)).StatusCode);
        var v = await Version(mgr, id);
        Assert.Equal(HttpStatusCode.Forbidden, (await assigner.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, locationId = loc, version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await assigner.Post($"/api/assets/{id}/transfer", new { toUserId = b.Id, version = v })).StatusCode);          // a plain hand-over is fine
    }
}
