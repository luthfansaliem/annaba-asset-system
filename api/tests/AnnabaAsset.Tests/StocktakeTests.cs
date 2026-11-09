using System.Net;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Physical counts: freeze, scan, find differences, reconcile, close (PRD STK-001…005).</summary>
[Collection("db")]
public sealed class StocktakeTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "S" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    /// <summary>Counts are one-at-a-time per organisation, so each test gets its own organisation (and its own manager).</summary>
    private sealed record World(TestBrowser Mgr, TestBrowser Cust, Guid Tenant, Guid Cat, Guid LocA, Guid LocA1, Guid LocB);

    private async Task<TestBrowser> LoginIn(Guid tenant, string role)
    {
        var email = $"st{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
            var hasher = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>(scope.ServiceProvider);
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Counter " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return b;
    }

    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "sk" + tenant.ToString("N")[..8], Name = "Count org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var mgr = await LoginIn(tenant, "asset_manager"); var cust = await LoginIn(tenant, "asset_custodian");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Count cat", codePrefix = Prefix() }));
        var a = await Created(await mgr.Post("/api/locations", new { code = "A", name = "Building A" }));
        var a1 = await Created(await mgr.Post("/api/locations", new { code = "A1", name = "Room A1", parentId = a }));
        var b = await Created(await mgr.Post("/api/locations", new { code = "B", name = "Building B" }));
        return new World(mgr, cust, tenant, cat, a, a1, b);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<(Guid id, string tag)> NewAsset(World w, Guid? location, string name = "Chair")
    {
        var res = await w.Mgr.Post("/api/assets", new { name = name + " " + Guid.NewGuid().ToString("N")[..4], categoryId = w.Cat, locationId = location, status = "InStock" });
        var body = await res.Body(); Assert.Equal(HttpStatusCode.Created, res.StatusCode); return (body.GetProperty("id").GetGuid(), body.GetProperty("tag").GetString()!);
    }
    private static async Task<Guid> Start(World w, Guid? loc, string name = "Q4 count")
        => await Created(await w.Mgr.Post("/api/stocktakes", new { name, locationId = loc }));
    private static async Task<System.Text.Json.JsonElement> Items(World w, Guid st, string filter = "all", string? q = null)
        => (await (await w.Mgr.Get($"/api/stocktakes/{st}/items?filter={filter}&pageSize=100{(q is null ? "" : "&q=" + q)}")).Body()).GetProperty("data");
    private static async Task<System.Text.Json.JsonElement> Summary(World w, Guid st) => await (await w.Mgr.Get($"/api/stocktakes/{st}")).Body();
    private static Guid ItemOf(System.Text.Json.JsonElement items, string tag) => items.EnumerateArray().First(i => i.GetProperty("tag").GetString() == tag).GetProperty("id").GetGuid();

    [Fact]
    public async Task Starting_freezes_what_is_expected_in_the_scope_only_one_count_is_open_and_permissions_are_enforced()
    {
        var w = await NewWorld();
        var (_, tA) = await NewAsset(w, w.LocA); var (_, tA1) = await NewAsset(w, w.LocA1); var (_, tB) = await NewAsset(w, w.LocB);

        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post("/api/stocktakes", new { name = "x" })).StatusCode);                                  // name too short
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Cust.Post("/api/stocktakes", new { name = "Custodian count" })).StatusCode);              // custodians count, they don't start
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post("/api/stocktakes", new { name = "Empty place", locationId = Guid.NewGuid() })).StatusCode);

        var st = await Start(w, w.LocA);                                                                                                           // Building A includes Room A1
        var items = await Items(w, st);
        Assert.Equal(new[] { tA, tA1 }.Order(), items.EnumerateArray().Select(i => i.GetProperty("tag").GetString()!).Order());
        var sum = await Summary(w, st); Assert.Equal(2, sum.GetProperty("expected").GetInt32()); Assert.Equal(2, sum.GetProperty("pending").GetInt32()); Assert.Equal("Open", sum.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post("/api/stocktakes", new { name = "Second count" })).StatusCode);                  // one at a time

        // the frozen list does not change when the register does
        var (_, tNew) = await NewAsset(w, w.LocA);
        Assert.Equal(2, (await Summary(w, st)).GetProperty("expected").GetInt32());
        var plain = await LoginIn(w.Tenant, "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get("/api/stocktakes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Get("/api/stocktakes")).StatusCode);
    }

    [Fact]
    public async Task Scanning_marks_found_elsewhere_damaged_and_unexpected_and_accepts_the_label_url()
    {
        var w = await NewWorld();
        var (_, t1) = await NewAsset(w, w.LocA); var (_, t2) = await NewAsset(w, w.LocA); var (_, t3) = await NewAsset(w, w.LocA); var (_, outsider) = await NewAsset(w, w.LocB);
        var st = await Start(w, w.LocA);

        // found in place; the QR url works as well as the bare tag; case does not matter
        var r1 = await (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = $"https://assets.example.com/a/{t1}" })).Body();
        Assert.Equal("Found", r1.GetProperty("item").GetProperty("result").GetString()); Assert.False(r1.GetProperty("recount").GetBoolean());
        // found somewhere else
        var r2 = await (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = t2.ToLowerInvariant(), locationId = w.LocB })).Body();
        Assert.Equal("FoundElsewhere", r2.GetProperty("item").GetProperty("result").GetString()); Assert.Equal("Building B", r2.GetProperty("item").GetProperty("foundLocation").GetString());
        // damaged needs a note
        Assert.Equal((HttpStatusCode)422, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = t3, result = "Damaged" })).StatusCode);
        var r3 = await (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = t3, result = "Damaged", note = "Leg is broken" })).Body();
        Assert.Equal("Damaged", r3.GetProperty("item").GetProperty("result").GetString());
        // something that was not on the list
        var r4 = await (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = outsider })).Body();
        Assert.True(r4.GetProperty("item").GetProperty("unexpected").GetBoolean());
        // unknown tags and bad input
        Assert.Equal((HttpStatusCode)422, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = "NOPE-2026-000001" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = "" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = t1, result = "Weird" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = t1, locationId = Guid.NewGuid() })).StatusCode);

        // a recount replaces the earlier result
        var again = await (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = t2 })).Body();
        Assert.True(again.GetProperty("recount").GetBoolean()); Assert.Equal("Found", again.GetProperty("item").GetProperty("result").GetString());

        var sum = await Summary(w, st);
        Assert.Equal(3, sum.GetProperty("expected").GetInt32()); Assert.Equal(3, sum.GetProperty("found").GetInt32()); Assert.Equal(1, sum.GetProperty("damaged").GetInt32());
        Assert.Equal(1, sum.GetProperty("unexpected").GetInt32()); Assert.Equal(100.0, sum.GetProperty("foundPercent").GetDouble());
        Assert.Equal(HttpStatusCode.Forbidden, (await (await LoginIn(w.Tenant, "security_auditor")).Post($"/api/stocktakes/{st}/count", new { tag = t1 })).StatusCode); // auditors read, they don't count
    }

    [Fact]
    public async Task A_count_cannot_close_until_everything_is_counted_and_every_difference_is_resolved()
    {
        var w = await NewWorld();
        var (idOk, tOk) = await NewAsset(w, w.LocA); var (idGone, tGone) = await NewAsset(w, w.LocA); var (idMoved, tMoved) = await NewAsset(w, w.LocA);
        var (idBroken, tBroken) = await NewAsset(w, w.LocA); var (idExtra, tExtra) = await NewAsset(w, w.LocB);
        var st = await Start(w, w.LocA);

        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/stocktakes/{st}/close", new { })).StatusCode);                              // nothing counted yet
        await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tOk });
        await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tMoved, locationId = w.LocB });
        await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tBroken, result = "Damaged", note = "Cracked" });
        await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tExtra, locationId = w.LocA });
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Cust.Post($"/api/stocktakes/{st}/finish-counting", new { })).StatusCode);                   // only managers finish counting
        Assert.Equal(1, (await (await w.Mgr.Post($"/api/stocktakes/{st}/finish-counting", new { })).Body()).GetProperty("missing").GetInt32());     // the one nobody scanned
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/stocktakes/{st}/close", new { })).StatusCode);                              // differences open

        var items = await Items(w, st, "unresolved"); Assert.Equal(4, items.GetArrayLength());
        // the rules for each resolution
        var missing = ItemOf(items, tGone); var moved = ItemOf(items, tMoved); var broken = ItemOf(items, tBroken); var extra = ItemOf(items, tExtra);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Cust.Post($"/api/stocktakes/{st}/items/{missing}/resolve", new { resolution = "Explained", note = "x y z" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{missing}/resolve", new { resolution = "MarkedLost" })).StatusCode);                // reason needed
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{missing}/resolve", new { resolution = "Corrected", note = "n/a" })).StatusCode);   // nowhere to correct to
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{broken}/resolve", new { resolution = "MarkedLost", note = "no no" })).StatusCode); // it is not missing
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{broken}/resolve", new { resolution = "Bogus" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{missing}/resolve", new { resolution = "MarkedLost", note = "Searched twice, not here" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{moved}/resolve", new { resolution = "Corrected" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{broken}/resolve", new { resolution = "Maintenance" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/stocktakes/{st}/close", new { })).StatusCode);                              // one left
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{extra}/resolve", new { resolution = "Explained", note = "Borrowed from Building B" })).StatusCode);

        // the resolutions acted on the register
        async Task<System.Text.Json.JsonElement> A(Guid id) => await (await w.Mgr.Get($"/api/assets/{id}")).Body();
        Assert.Equal("Lost", (await A(idGone)).GetProperty("status").GetString());
        Assert.Equal(w.LocB, (await A(idMoved)).GetProperty("locationId").GetGuid());
        Assert.Equal("InMaintenance", (await A(idBroken)).GetProperty("status").GetString());
        Assert.Equal("InStock", (await A(idOk)).GetProperty("status").GetString());
        Assert.Contains("location_corrected", (await (await w.Mgr.Get($"/api/assets/{idMoved}/events")).Body()).EnumerateArray().Select(e => e.GetProperty("type").GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/close", new { })).StatusCode);
        var sum = await Summary(w, st); Assert.Equal("Closed", sum.GetProperty("status").GetString()); Assert.Equal(0, sum.GetProperty("unresolved").GetInt32());
        // closed means closed
        Assert.Equal(HttpStatusCode.Conflict, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tOk })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/stocktakes/{st}/close", new { })).StatusCode);
        // and a new count can start
        Assert.NotEqual(Guid.Empty, await Start(w, null, "Next count"));
        foreach (var action in new[] { "stocktake.start", "stocktake.count", "stocktake.finish_counting", "stocktake.resolve", "stocktake.close" })
            Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(x => x.TenantId == w.Tenant && x.Action == action).ToListAsync()));
    }

    [Fact]
    public async Task The_report_exports_every_row_and_filters_work()
    {
        var w = await NewWorld();
        var (_, t1) = await NewAsset(w, w.LocA, "Desk, large"); var (_, t2) = await NewAsset(w, w.LocA);
        var st = await Start(w, w.LocA);
        await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = t1 });
        Assert.Single((await Items(w, st, "found")).EnumerateArray()); Assert.Single((await Items(w, st, "pending")).EnumerateArray());
        Assert.Single((await Items(w, st, "all", t2.ToLowerInvariant())).EnumerateArray());
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Get($"/api/stocktakes/{st}/items?filter=bogus")).StatusCode);

        var res = await w.Cust.Get($"/api/stocktakes/{st}/export");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode); Assert.Equal("text/csv", res.Content.Headers.ContentType!.MediaType);
        var csv = await res.Content.ReadAsStringAsync();
        Assert.Contains(t1, csv); Assert.Contains(t2, csv); Assert.Contains("\"Desk, large", csv); Assert.Equal(3, csv.TrimEnd().Split('\n').Length);
    }

    [Fact]
    public async Task Another_organisation_cannot_see_or_touch_a_count()
    {
        var w = await NewWorld(); var (_, tag) = await NewAsset(w, w.LocA); var st = await Start(w, w.LocA);
        var other = await NewWorld();
        Assert.Equal(HttpStatusCode.NotFound, (await other.Mgr.Get($"/api/stocktakes/{st}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Mgr.Get($"/api/stocktakes/{st}/items")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Cust.Post($"/api/stocktakes/{st}/count", new { tag })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Mgr.Post($"/api/stocktakes/{st}/close", new { })).StatusCode);
        Assert.Empty((await (await other.Mgr.Get("/api/stocktakes")).Body()).EnumerateArray());
        // their own count starts independently of ours (each organisation has its own "one open count")
        await NewAsset(other, null); Assert.NotEqual(Guid.Empty, await Start(other, null, "Their count"));
    }
}
