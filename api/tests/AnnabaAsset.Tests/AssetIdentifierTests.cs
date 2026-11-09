using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>RFID tag codes (docs/asset-management/14-rfid-design.md, phase 0): pairing, one use per code, lookup by code, counting many at once, and that reading never changes an asset.</summary>
[Collection("db")]
public sealed class AssetIdentifierTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Hex() => Guid.NewGuid().ToString("N").ToUpperInvariant()[..24];
    private static string Prefix() => "R" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(Guid Tenant, TestBrowser Mgr, Guid Cat);

    private async Task<TestBrowser> LoginIn(Guid tenant, string role)
    {
        var email = $"rf{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Rfid " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return b;
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    /// <summary>A separate organisation, so an open stocktake here never collides with another test's.</summary>
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "rf" + tenant.ToString("N")[..8], Name = "Rfid org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var mgr = await LoginIn(tenant, "asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Rfid cat", codePrefix = Prefix() }));
        return new World(tenant, mgr, cat);
    }
    private static async Task<Guid> NewAsset(TestBrowser b, Guid cat, string name) => await Created(await b.Post("/api/assets", new { name, categoryId = cat, status = "InStock" }));
    private static async Task<JsonElement> Body(HttpResponseMessage res) => await res.Body();

    [Fact]
    public async Task Pairing_cleans_the_code_lists_it_and_retires_the_previous_chip()
    {
        var w = await NewWorld(); var a = await NewAsset(w.Mgr, w.Cat, "Pairing laptop");
        var code = Hex(); var spaced = string.Join(" ", Enumerable.Range(0, 6).Select(i => code.Substring(i * 4, 4))).ToLowerInvariant();

        var first = await Body(await w.Mgr.Post($"/api/assets/{a}/identifiers", new { epc = spaced }));
        Assert.Equal(code, first.EnumerateArray().Single().GetProperty("value").GetString()); // spaces and case are cleaned
        Assert.Equal("Active", first[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{a}/identifiers", new { epc = code })).StatusCode); // pairing the same chip again changes nothing

        var next = Hex();
        var list = (await Body(await w.Mgr.Post($"/api/assets/{a}/identifiers", new { epc = "0x" + next }))).EnumerateArray().ToList();
        Assert.Equal(2, list.Count);
        Assert.Equal(next, list.Single(i => i.GetProperty("status").GetString() == "Active").GetProperty("value").GetString());
        Assert.Equal(code, list.Single(i => i.GetProperty("status").GetString() == "Retired").GetProperty("value").GetString());

        var events = (await Body(await w.Mgr.Get($"/api/assets/{a}/events"))).EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToList();
        Assert.Contains("tag_paired", events); Assert.Contains("tag_retired", events);
    }

    [Fact]
    public async Task A_code_is_used_once_ever_and_only_inside_its_own_organisation()
    {
        var w = await NewWorld(); var a = await NewAsset(w.Mgr, w.Cat, "First owner"); var b = await NewAsset(w.Mgr, w.Cat, "Second owner");
        var code = Hex();
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{a}/identifiers", new { epc = code })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/assets/{b}/identifiers", new { epc = code })).StatusCode); // paired with another asset

        var id = (await Body(await w.Mgr.Get($"/api/assets/{a}/identifiers")))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/assets/{a}/identifiers/{id}/retire")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/assets/{b}/identifiers", new { epc = code })).StatusCode); // retired: never handed to another asset

        var other = await NewWorld(); var o = await NewAsset(other.Mgr, other.Cat, "Other organisation");
        Assert.Equal(HttpStatusCode.OK, (await other.Mgr.Post($"/api/assets/{o}/identifiers", new { epc = code })).StatusCode); // the same code in another organisation is a different tag
        Assert.Empty((await Body(await w.Mgr.Get($"/api/assets/{b}/identifiers"))).EnumerateArray());
    }

    [Fact]
    public async Task Bad_codes_missing_rights_and_archived_assets_are_refused()
    {
        var w = await NewWorld(); var a = await NewAsset(w.Mgr, w.Cat, "Guarded");
        foreach (var bad in new[] { "", "   ", "XYZ12345", "ABC", "E2801160600002040", new string('A', 66) }) Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/assets/{a}/identifiers", new { epc = bad })).StatusCode);

        var plain = await LoginIn(w.Tenant, "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Post($"/api/assets/{a}/identifiers", new { epc = Hex() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get($"/api/assets/{a}/identifiers")).StatusCode);

        Assert.True((await w.Mgr.Post($"/api/assets/{a}/archive", new { reason = "test" })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/assets/{a}/identifiers", new { epc = Hex() })).StatusCode);
    }

    [Fact]
    public async Task Import_checks_first_and_saves_a_file_only_when_every_row_is_right()
    {
        var w = await NewWorld(); var a = await NewAsset(w.Mgr, w.Cat, "Import one"); var b = await NewAsset(w.Mgr, w.Cat, "Import two");
        async Task<string> TagOf(Guid id) => (await Body(await w.Mgr.Get($"/api/assets/{id}"))).GetProperty("tag").GetString()!;
        var ta = await TagOf(a); var tb = await TagOf(b); var ca = Hex(); var cb = Hex();

        var wrong = await Body(await w.Mgr.Post("/api/assets/identifiers/import", new { dryRun = false, rows = new object[] { new { tag = ta, epc = ca }, new { tag = "NO-SUCH-TAG", epc = cb } } }));
        Assert.False(wrong.GetProperty("saved").GetBoolean()); Assert.Equal(1, wrong.GetProperty("errors").GetInt32());
        Assert.Empty((await Body(await w.Mgr.Get($"/api/assets/{a}/identifiers"))).EnumerateArray()); // the good row was not applied on its own

        var dup = await Body(await w.Mgr.Post("/api/assets/identifiers/import", new { rows = new object[] { new { tag = ta, epc = ca }, new { tag = tb, epc = ca } } }));
        Assert.Equal("This code appears twice in the file.", dup.GetProperty("rows")[1].GetProperty("reason").GetString());

        var check = await Body(await w.Mgr.Post("/api/assets/identifiers/import", new { rows = new object[] { new { tag = ta, epc = ca }, new { tag = tb, epc = cb } } })); // default: a dry run
        Assert.False(check.GetProperty("saved").GetBoolean()); Assert.Equal(2, check.GetProperty("ok").GetInt32());
        Assert.Empty((await Body(await w.Mgr.Get($"/api/assets/{a}/identifiers"))).EnumerateArray());

        var done = await Body(await w.Mgr.Post("/api/assets/identifiers/import", new { dryRun = false, rows = new object[] { new { tag = ta, epc = ca }, new { tag = tb, epc = cb } } }));
        Assert.True(done.GetProperty("saved").GetBoolean());
        Assert.Equal(ca, (await Body(await w.Mgr.Get($"/api/assets/{a}/identifiers")))[0].GetProperty("value").GetString());
        Assert.Equal(cb, (await Body(await w.Mgr.Get($"/api/assets/{b}/identifiers")))[0].GetProperty("value").GetString());
    }

    [Fact]
    public async Task The_register_search_finds_an_asset_by_its_chip_code()
    {
        var w = await NewWorld(); var a = await NewAsset(w.Mgr, w.Cat, "Find me by chip"); await NewAsset(w.Mgr, w.Cat, "Not me");
        var code = Hex(); await w.Mgr.Post($"/api/assets/{a}/identifiers", new { epc = code });
        var hit = (await Body(await w.Mgr.Get($"/api/assets?q={code.ToLowerInvariant()}"))).GetProperty("data").EnumerateArray().ToList();
        Assert.Single(hit); Assert.Equal("Find me by chip", hit[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Counting_by_chip_code_one_at_a_time_and_many_at_once_follows_the_same_rules_and_changes_nothing_else()
    {
        var w = await NewWorld();
        var a = await NewAsset(w.Mgr, w.Cat, "Counted A"); var b = await NewAsset(w.Mgr, w.Cat, "Counted B"); var c = await NewAsset(w.Mgr, w.Cat, "Not counted");
        var ca = Hex(); var cb = Hex(); var cc = Hex();
        foreach (var (id, code) in new[] { (a, ca), (b, cb), (c, cc) }) Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{id}/identifiers", new { epc = code })).StatusCode);
        var stocktake = await Created(await w.Mgr.Post("/api/stocktakes", new { name = "RFID count" }));
        var late = await NewAsset(w.Mgr, w.Cat, "Added after the count started"); var cl = Hex(); await w.Mgr.Post($"/api/assets/{late}/identifiers", new { epc = cl });
        var retired = Hex(); var oldAsset = await NewAsset(w.Mgr, w.Cat, "Old chip"); await w.Mgr.Post($"/api/assets/{oldAsset}/identifiers", new { epc = retired });
        await w.Mgr.Post($"/api/assets/{oldAsset}/identifiers", new { epc = Hex() }); // replaces it: `retired` is now a dead code
        async Task<JsonElement> Snapshot(Guid id) => await Body(await w.Mgr.Get($"/api/assets/{id}"));
        var before = await Snapshot(a);

        // one scan with the code instead of the tag
        var one = await w.Mgr.Post($"/api/stocktakes/{stocktake}/count", new { tag = ca });
        Assert.Equal(HttpStatusCode.OK, one.StatusCode); Assert.Equal("Found", (await Body(one)).GetProperty("item").GetProperty("result").GetString());

        // many at once: A again (a recount), B, an asset outside the frozen list, a retired code, a made-up code, and B twice
        var batch = await Body(await w.Mgr.Post($"/api/stocktakes/{stocktake}/count-batch", new { reads = new object[] { new { epc = ca }, new { epc = cb }, new { epc = cb.ToLowerInvariant() }, new { epc = cl }, new { epc = retired }, new { epc = Hex() } } }));
        Assert.Equal(6, batch.GetProperty("received").GetInt32());
        Assert.Equal(3, batch.GetProperty("counted").GetInt32());      // A, B (once), the late one
        Assert.Equal(1, batch.GetProperty("recounted").GetInt32());    // A had been scanned already
        Assert.Equal(1, batch.GetProperty("unexpected").GetInt32());   // the one that was not in the frozen list
        Assert.Equal(2, batch.GetProperty("unknown").GetArrayLength()); // the retired code and the made-up one
        Assert.Contains(retired, batch.GetProperty("unknown").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(0, batch.GetProperty("refused").GetArrayLength());

        var items = (await Body(await w.Mgr.Get($"/api/stocktakes/{stocktake}/items?pageSize=100"))).GetProperty("data").EnumerateArray().ToDictionary(i => i.GetProperty("name").GetString()!, i => i);
        Assert.Equal("Found", items["Counted A"].GetProperty("result").GetString()); Assert.Equal("Found", items["Counted B"].GetProperty("result").GetString());
        Assert.Equal("Pending", items["Not counted"].GetProperty("result").GetString());
        Assert.True(items["Added after the count started"].GetProperty("unexpected").GetBoolean());

        // reading identified assets and nothing else: status, holder, location and version are untouched
        var after = await Snapshot(a);
        foreach (var p in new[] { "status", "version", "locationId", "holderUserId", "costCenterId" }) Assert.Equal(before.TryGetProperty(p, out var x) ? x.ToString() : "", after.TryGetProperty(p, out var y) ? y.ToString() : "");
    }

    [Fact]
    public async Task A_batch_needs_at_least_one_tag_stays_under_the_limit_and_needs_an_open_count()
    {
        var w = await NewWorld(); await NewAsset(w.Mgr, w.Cat, "Something to count"); // a count needs at least one asset in its list
        var stocktake = await Created(await w.Mgr.Post("/api/stocktakes", new { name = "Limits" }));
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/stocktakes/{stocktake}/count-batch", new { reads = Array.Empty<object>() })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/stocktakes/{stocktake}/count-batch", new { reads = Enumerable.Range(0, 501).Select(_ => new { epc = Hex() }).ToArray() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/stocktakes/{stocktake}/count-batch", new { reads = Enumerable.Range(0, 500).Select(_ => new { epc = Hex() }).ToArray() })).StatusCode); // the limit itself is allowed

        var plain = await LoginIn(w.Tenant, "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Post($"/api/stocktakes/{stocktake}/count-batch", new { reads = new[] { new { epc = Hex() } } })).StatusCode);
    }
}
