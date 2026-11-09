using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Spot checks (a random share of the assets) and counts that start by themselves on a schedule (PRD STK-006).</summary>
[Collection("db")]
public sealed class StocktakeScheduleTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static string Prefix() => "K" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(TestBrowser Mgr, string MgrEmail, TestBrowser Cust, Guid Tenant, Guid Cat, Guid LocA, Guid LocB);

    private async Task<(TestBrowser b, string email)> LoginIn(Guid tenant, string role)
    {
        var email = $"sk{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
            var hasher = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>(scope.ServiceProvider);
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Sched " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return (b, email);
    }

    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "ss" + tenant.ToString("N")[..8], Name = "Spot org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var (mgr, email) = await LoginIn(tenant, "asset_manager"); var (cust, _) = await LoginIn(tenant, "asset_custodian");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Spot cat", codePrefix = Prefix() }));
        var a = await Created(await mgr.Post("/api/locations", new { code = "A", name = "Building A" }));
        var b = await Created(await mgr.Post("/api/locations", new { code = "B", name = "Building B" }));
        return new World(mgr, email, cust, tenant, cat, a, b);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<string> NewAsset(World w, Guid location)
    {
        var res = await w.Mgr.Post("/api/assets", new { name = "Desk " + Guid.NewGuid().ToString("N")[..4], categoryId = w.Cat, locationId = location, status = "InStock" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode); return (await res.Body()).GetProperty("tag").GetString()!;
    }
    private static async Task<JsonElement> Items(World w, Guid st) => (await (await w.Mgr.Get($"/api/stocktakes/{st}/items?pageSize=100")).Body()).GetProperty("data");
    private static async Task<JsonElement> Schedules(World w) => await (await w.Mgr.Get("/api/stocktake-schedules")).Body();

    [Fact]
    public async Task A_spot_check_counts_a_random_share_and_refuses_assets_it_did_not_pick()
    {
        var w = await NewWorld();
        var inScope = new List<string>(); for (var i = 0; i < 10; i++) inScope.Add(await NewAsset(w, w.LocA));
        var outside = await NewAsset(w, w.LocB);

        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post("/api/stocktakes", new { name = "Bad share", locationId = w.LocA, samplePercent = 0 })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post("/api/stocktakes", new { name = "Bad share", locationId = w.LocA, samplePercent = 101 })).StatusCode);

        var st = await Created(await w.Mgr.Post("/api/stocktakes", new { name = "Spot check A", locationId = w.LocA, samplePercent = 30 }));
        var sum = await (await w.Mgr.Get($"/api/stocktakes/{st}")).Body();
        Assert.Equal(3, sum.GetProperty("expected").GetInt32()); Assert.Equal(30, sum.GetProperty("samplePercent").GetInt32()); Assert.Equal(10, sum.GetProperty("scopeTotal").GetInt32());
        var picked = (await Items(w, st)).EnumerateArray().Select(i => i.GetProperty("tag").GetString()!).ToList();
        Assert.Equal(3, picked.Distinct().Count()); Assert.All(picked, t => Assert.Contains(t, inScope));

        // one of the assets that was not picked is refused; something from another place is a normal "unexpected" find
        var skipped = inScope.First(t => !picked.Contains(t));
        var refused = await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = skipped });
        Assert.Equal((HttpStatusCode)422, refused.StatusCode); Assert.Contains("sample", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = picked[0] })).StatusCode);
        var stray = await (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = outside })).Body();
        Assert.True(stray.GetProperty("item").GetProperty("unexpected").GetBoolean());
        Assert.Equal(3, (await (await w.Mgr.Get($"/api/stocktakes/{st}")).Body()).GetProperty("expected").GetInt32());
    }

    [Fact]
    public async Task One_hundred_percent_and_no_percentage_both_count_everything()
    {
        var w = await NewWorld();
        for (var i = 0; i < 4; i++) await NewAsset(w, w.LocA);
        var all = await Created(await w.Mgr.Post("/api/stocktakes", new { name = "Everything", locationId = w.LocA, samplePercent = 100 }));
        var sum = await (await w.Mgr.Get($"/api/stocktakes/{all}")).Body();
        Assert.Equal(4, sum.GetProperty("expected").GetInt32()); Assert.Equal(JsonValueKind.Null, sum.GetProperty("samplePercent").ValueKind);
    }

    [Fact]
    public async Task A_schedule_starts_a_count_when_due_moves_on_and_never_doubles_up_with_an_open_count()
    {
        var w = await NewWorld();
        for (var i = 0; i < 5; i++) await NewAsset(w, w.LocA);
        var body = (string name, DateOnly? first, int? every = 3, int? pct = null) => new { name, locationId = w.LocA, everyMonths = every, samplePercent = pct, firstDueDate = first is null ? null : D(first.Value) };

        // rules: managers only, a sensible interval, a date that isn't in the past
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Cust.Post("/api/stocktake-schedules", body("Quarterly count", Today))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post("/api/stocktake-schedules", body("Quarterly count", Today, 0))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post("/api/stocktake-schedules", body("Quarterly count", Today.AddDays(-1)))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post("/api/stocktake-schedules", body("ab", Today))).StatusCode);

        var id = await Created(await w.Mgr.Post("/api/stocktake-schedules", body("Quarterly count", Today, 3, 40)));
        var future = await Created(await w.Mgr.Post("/api/stocktake-schedules", body("Next year", Today.AddMonths(12), 12)));
        Assert.Equal(2, (await Schedules(w)).GetArrayLength());

        // running now starts only the one that is due
        var run = await (await w.Mgr.Post("/api/stocktake-schedules/run")).Body();
        Assert.Equal(1, run.GetProperty("started").GetInt32());
        var list = (await Schedules(w)).EnumerateArray().ToList();
        var mine = list.First(s => s.GetProperty("id").GetGuid() == id);
        Assert.Equal(D(Today.AddMonths(3)), mine.GetProperty("nextDueDate").GetString()); Assert.NotEqual(JsonValueKind.Null, mine.GetProperty("lastRunAt").ValueKind);
        var made = mine.GetProperty("lastStocktakeId").GetGuid();
        var sum = await (await w.Mgr.Get($"/api/stocktakes/{made}")).Body();
        Assert.Equal("Open", sum.GetProperty("status").GetString()); Assert.True(sum.GetProperty("scheduled").GetBoolean()); Assert.Equal(2, sum.GetProperty("expected").GetInt32()); Assert.Equal(40, sum.GetProperty("samplePercent").GetInt32());
        Assert.StartsWith("Quarterly count", sum.GetProperty("name").GetString());
        await _seed.Mail.WaitFor(w.MgrEmail, "stocktake has started");

        // running again changes nothing, and a second due schedule waits while a count is open
        Assert.Equal(0, (await (await w.Mgr.Post("/api/stocktake-schedules/run")).Body()).GetProperty("started").GetInt32());
        var waiting = await Created(await w.Mgr.Post("/api/stocktake-schedules", body("Monthly spot check", Today, 1)));
        Assert.Equal(0, (await (await w.Mgr.Post("/api/stocktake-schedules/run")).Body()).GetProperty("started").GetInt32());
        Assert.Equal(D(Today), (await Schedules(w)).EnumerateArray().First(s => s.GetProperty("id").GetGuid() == waiting).GetProperty("nextDueDate").GetString());

        // once the count is closed, the waiting schedule starts its own
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/stocktakes/{made}/finish-counting")).StatusCode);
        foreach (var item in (await Items(w, made)).EnumerateArray())
            Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{made}/items/{item.GetProperty("id").GetGuid()}/resolve", new { resolution = "Explained", note = "Checked on site" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{made}/close")).StatusCode);
        Assert.Equal(1, (await (await w.Mgr.Post("/api/stocktake-schedules/run")).Body()).GetProperty("started").GetInt32());

        // edit and remove
        var current = (await Schedules(w)).EnumerateArray().First(s => s.GetProperty("id").GetGuid() == future);
        var put = await w.Mgr.SendAsync(HttpMethod.Put, $"/api/stocktake-schedules/{future}", new { name = "Next year (renamed)", locationId = w.LocA, everyMonths = 6, firstDueDate = D(Today.AddMonths(12)), active = false, version = current.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode); Assert.False((await put.Body()).GetProperty("active").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.SendAsync(HttpMethod.Put, $"/api/stocktake-schedules/{future}", new { name = "Stale", everyMonths = 6, version = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.SendAsync(HttpMethod.Delete, $"/api/stocktake-schedules/{future}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Cust.SendAsync(HttpMethod.Delete, $"/api/stocktake-schedules/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_schedule_with_nothing_in_scope_moves_on_without_starting_a_count()
    {
        var w = await NewWorld();                                                                       // no assets at all
        var id = await Created(await w.Mgr.Post("/api/stocktake-schedules", new { name = "Empty place", locationId = w.LocB, everyMonths = 1, firstDueDate = D(Today) }));
        Assert.Equal(0, (await (await w.Mgr.Post("/api/stocktake-schedules/run")).Body()).GetProperty("started").GetInt32());
        var s = (await Schedules(w)).EnumerateArray().First(x => x.GetProperty("id").GetGuid() == id);
        Assert.Equal(D(Today.AddMonths(1)), s.GetProperty("nextDueDate").GetString()); Assert.Equal(JsonValueKind.Null, s.GetProperty("lastStocktakeId").ValueKind);
        Assert.Empty((await (await w.Mgr.Get("/api/stocktakes")).Body()).EnumerateArray());
    }

    [Fact]
    public async Task A_scan_replayed_from_an_offline_phone_keeps_its_own_time_and_never_overwrites_a_newer_count()
    {
        var w = await NewWorld();
        var tagA = await NewAsset(w, w.LocA); var tagB = await NewAsset(w, w.LocA);
        var st = await Created(await w.Mgr.Post("/api/stocktakes", new { name = "Offline check", locationId = w.LocA }));
        var started = DateTimeOffset.Parse((await (await w.Mgr.Get($"/api/stocktakes/{st}")).Body()).GetProperty("startedAt").GetString()!);
        fx.Clock.Advance(TimeSpan.FromMinutes(5));                                                                // the clock is fixed in tests, so move it on
        async Task<JsonElement> Row(string tag) => (await Items(w, st)).EnumerateArray().First(i => i.GetProperty("tag").GetString() == tag);

        // someone counts A online; a phone that was offline earlier then replays an older scan of A: the newer count stands
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tagA, result = "Found" })).StatusCode);
        var older = await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tagA, result = "Damaged", note = "Cracked screen", countedAt = started.AddMilliseconds(1) });
        Assert.Equal(HttpStatusCode.OK, older.StatusCode);
        Assert.Equal("Found", (await Row(tagA)).GetProperty("result").GetString());

        // a replayed scan of B keeps the time it was really taken; a time in the future or before the count started is ignored
        var at = started.AddSeconds(1);
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tagB, result = "Found", countedAt = at })).StatusCode);
        Assert.Equal(at.ToUnixTimeSeconds(), DateTimeOffset.Parse((await Row(tagB)).GetProperty("countedAt").GetString()!).ToUnixTimeSeconds());
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tagB, result = "Found", countedAt = DateTimeOffset.UtcNow.AddDays(3) })).StatusCode);
        Assert.True(DateTimeOffset.Parse((await Row(tagB)).GetProperty("countedAt").GetString()!) <= fx.Clock.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task A_replayed_scan_still_counts_after_finish_counting_and_an_identical_retry_keeps_the_resolution()
    {
        var w = await NewWorld();
        var tagA = await NewAsset(w, w.LocA); var tagB = await NewAsset(w, w.LocA);
        var st = await Created(await w.Mgr.Post("/api/stocktakes", new { name = "Replay rules", locationId = w.LocA }));
        var started = DateTimeOffset.Parse((await (await w.Mgr.Get($"/api/stocktakes/{st}")).Body()).GetProperty("startedAt").GetString()!);
        fx.Clock.Advance(TimeSpan.FromMinutes(5));
        async Task<JsonElement> Row(string tag) => (await Items(w, st)).EnumerateArray().First(i => i.GetProperty("tag").GetString() == tag);

        // a phone scanned A offline before the manager pressed "finish counting": the late arrival still turns "missing" into "found"
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/stocktakes/{st}/finish-counting")).StatusCode);
        Assert.Equal("Missing", (await Row(tagA)).GetProperty("result").GetString());
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tagA, result = "Found", countedAt = started.AddSeconds(30) })).StatusCode);
        Assert.Equal("Found", (await Row(tagA)).GetProperty("result").GetString());

        // B was scanned and judged, then the same scan is retried (the answer was lost): nothing is undone
        var at = started.AddSeconds(60);
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tagB, result = "Damaged", note = "Cracked", countedAt = at })).StatusCode);
        var item = (await Row(tagB)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{item}/resolve", new { resolution = "Maintenance", note = "To the workshop" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Post($"/api/stocktakes/{st}/count", new { tag = tagB, result = "Damaged", note = "Cracked", countedAt = at })).StatusCode);
        Assert.Equal("Maintenance", (await Row(tagB)).GetProperty("resolution").GetString());
    }
}
