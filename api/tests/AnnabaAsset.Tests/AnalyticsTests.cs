using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Analytics for every module: right numbers from known data, only what the caller may see, costs hidden without permission, nothing leaking across organisations.</summary>
[Collection("db")]
public sealed class AnalyticsTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private DateOnly ThisMonth => new(Today.Year, Today.Month, 1);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static string Prefix() => "Y" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(Guid Tenant, TestBrowser Mgr, TestBrowser Cust, TestBrowser Fin, TestBrowser Plain, User PlainUser, User HolderUser, TestBrowser Holder, Guid CatA, Guid CatB, Guid LocA);

    private async Task<(TestBrowser b, User u)> LoginIn(Guid tenant, string role)
    {
        var email = $"an{Guid.NewGuid():N}@test.local"; User? made = null;
        await _seed.Db(async db =>
        {
            using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
            var hasher = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>(scope.ServiceProvider);
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Analyst " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); made = u; return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return (b, made!);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "an" + tenant.ToString("N")[..8], Name = "Analytics org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var (mgr, _) = await LoginIn(tenant, "asset_manager"); var (cust, _) = await LoginIn(tenant, "asset_custodian"); var (fin, _) = await LoginIn(tenant, "finance_controller");
        var (plain, pu) = await LoginIn(tenant, "user"); var (holder, hu) = await LoginIn(tenant, "user");
        var a = await Created(await mgr.Post("/api/asset-categories", new { name = "Laptops", codePrefix = Prefix() }));
        var b = await Created(await mgr.Post("/api/asset-categories", new { name = "Chairs", codePrefix = Prefix() }));
        var loc = await Created(await mgr.Post("/api/locations", new { code = "HQ", name = "Head office" }));
        return new World(tenant, mgr, cust, fin, plain, pu, hu, holder, a, b, loc);
    }
    private static async Task<Guid> NewAsset(World w, Guid cat, decimal? cost = null, Guid? loc = null, string? warranty = null, string? acquired = null)
        => await Created(await w.Mgr.Post("/api/assets", new { name = "Item " + Guid.NewGuid().ToString("N")[..4], categoryId = cat, status = "InStock", acquisitionCost = cost, locationId = loc, warrantyUntil = warranty, acquisitionDate = acquired }));
    private static async Task<JsonElement> Get(TestBrowser b, string url) => await (await b.Get(url)).Body();
    private static Dictionary<string, int> Counts(JsonElement list) => list.EnumerateArray().ToDictionary(x => x.GetProperty("label").GetString()!, x => x.GetProperty("value").GetInt32());
    private static async Task<int> Version(TestBrowser b, Guid id) => (await Get(b, $"/api/assets/{id}")).GetProperty("version").GetInt32();

    [Fact]
    public async Task Register_analytics_count_the_right_things_and_hide_costs_from_people_who_cannot_see_them()
    {
        var w = await NewWorld();
        var a1 = await NewAsset(w, w.CatA, 10_000_000m, w.LocA, D(Today.AddDays(10)), D(Today.AddMonths(-6)));
        await NewAsset(w, w.CatA, 5_000_000m, w.LocA, D(Today.AddDays(-5)), D(Today.AddYears(-2)));
        await NewAsset(w, w.CatA, null, null, null, null);
        await NewAsset(w, w.CatB, 1_000_000m, null, D(Today.AddDays(60)), D(Today.AddYears(-6)));
        var gone = await NewAsset(w, w.CatB);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/assets/{gone}/archive", new { reason = "Duplicate entry" })).StatusCode);

        var r = await Get(w.Mgr, "/api/analytics/register");
        Assert.Equal(4, r.GetProperty("total").GetInt32()); Assert.Equal(1, r.GetProperty("archived").GetInt32());
        Assert.Equal(4, Counts(r.GetProperty("byStatus"))["InStock"]);
        var byCat = Counts(r.GetProperty("byCategory")); Assert.Equal(3, byCat["Laptops"]); Assert.Equal(1, byCat["Chairs"]);
        var byLoc = Counts(r.GetProperty("byLocation")); Assert.Equal(2, byLoc["Head office"]); Assert.Equal(2, byLoc["No location"]);
        var age = Counts(r.GetProperty("byAge")); Assert.Equal(1, age["Under 1 year"]); Assert.Equal(1, age["1–3 years"]); Assert.Equal(1, age["Over 5 years"]); Assert.Equal(1, age["Date not recorded"]);
        Assert.Equal(1, r.GetProperty("warrantyExpired").GetInt32()); Assert.Equal(1, r.GetProperty("warrantyWithin30").GetInt32()); Assert.Equal(2, r.GetProperty("warrantyWithin90").GetInt32()); Assert.Equal(1, r.GetProperty("withoutWarranty").GetInt32());
        var added = r.GetProperty("addedPerMonth").EnumerateArray().ToList();
        Assert.Equal(12, added.Count); Assert.Equal(4m, added[^1].GetProperty("value").GetDecimal()); Assert.Equal(ThisMonth.ToString("yyyy-MM"), added[^1].GetProperty("label").GetString());
        Assert.Equal(16_000_000m, r.GetProperty("costByCurrency")[0].GetProperty("value").GetDecimal());
        Assert.True(r.TryGetProperty("costByCategory", out _));

        // a custodian reads the register but never sees money
        var c = await Get(w.Cust, "/api/analytics/register");
        Assert.Equal(4, c.GetProperty("total").GetInt32()); Assert.False(c.TryGetProperty("costByCurrency", out _)); Assert.False(c.TryGetProperty("costByCategory", out _));
        Assert.DoesNotContain("16000000", c.GetRawText());
        _ = a1;
    }

    [Fact]
    public async Task Every_module_endpoint_needs_its_own_permission_and_the_overview_shows_only_what_the_caller_may_read()
    {
        var w = await NewWorld();
        foreach (var path in new[] { "register", "custody", "stocktake", "maintenance", "finance" })
            Assert.Equal(HttpStatusCode.Forbidden, (await w.Plain.Get($"/api/analytics/{path}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Cust.Get("/api/analytics/finance")).StatusCode);          // custodians don't see finance
        Assert.Equal(HttpStatusCode.OK, (await w.Cust.Get("/api/analytics/maintenance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Fin.Get("/api/analytics/stocktake")).StatusCode);         // finance controllers don't see stocktakes
        Assert.Equal(HttpStatusCode.Unauthorized, (await TestBrowser.Create(fx.Factory).Get("/api/analytics/overview")).StatusCode);

        var plain = await Get(w.Plain, "/api/analytics/overview");
        foreach (var k in new[] { "register", "custody", "stocktake", "maintenance", "finance" }) Assert.Equal(JsonValueKind.Null, plain.GetProperty(k).ValueKind);
        Assert.Equal(0, plain.GetProperty("mine").GetProperty("holding").GetInt32());

        var cust = await Get(w.Cust, "/api/analytics/overview");
        Assert.NotEqual(JsonValueKind.Null, cust.GetProperty("register").ValueKind); Assert.NotEqual(JsonValueKind.Null, cust.GetProperty("maintenance").ValueKind);
        Assert.Equal(JsonValueKind.Null, cust.GetProperty("finance").ValueKind);
    }

    [Fact]
    public async Task Custody_analytics_follow_hand_overs_transfers_returns_and_requests()
    {
        var w = await NewWorld();
        var a = await NewAsset(w, w.CatA); var b = await NewAsset(w, w.CatA); var c = await NewAsset(w, w.CatA);
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{a}/check-out", new { holderUserId = w.HolderUser.Id, version = await Version(w.Mgr, a) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{b}/check-out", new { holderUserId = w.HolderUser.Id, version = await Version(w.Mgr, b) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{c}/check-out", new { holderUserId = w.HolderUser.Id, version = await Version(w.Mgr, c) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{c}/transfer", new { toUserId = w.PlainUser.Id, version = await Version(w.Mgr, c) })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/assets/{b}/check-in", new { condition = "Damaged", version = await Version(w.Mgr, b) })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await w.Holder.Post("/api/asset-requests", new { kind = "NewAsset", categoryId = w.CatA, reason = "Need a second laptop for field work" })).StatusCode);

        var k = await Get(w.Mgr, "/api/analytics/custody");
        Assert.Equal(2, k.GetProperty("heldNow").GetInt32());                                                                  // a with the holder, c with the other person
        Assert.Equal(0, k.GetProperty("overdueNow").GetInt32());
        Assert.Equal(4m, k.GetProperty("handOversPerMonth").EnumerateArray().Last().GetProperty("value").GetDecimal());       // three check-outs and one transfer
        Assert.Equal(1m, k.GetProperty("transfersPerMonth").EnumerateArray().Last().GetProperty("value").GetDecimal());
        Assert.Equal(2m, k.GetProperty("returnsPerMonth").EnumerateArray().Last().GetProperty("value").GetDecimal());         // b, and c's first custody ended by the transfer
        Assert.Equal(1, Counts(k.GetProperty("returnCondition"))["Damaged"]);
        Assert.Equal(2, k.GetProperty("topHolders").GetArrayLength()); Assert.Equal(1, k.GetProperty("requestsPending").GetInt32());
        Assert.Equal(2, k.GetProperty("receiptsUnconfirmed").GetInt32());

        var mine = (await Get(w.Holder, "/api/analytics/overview")).GetProperty("mine");
        Assert.Equal(1, mine.GetProperty("holding").GetInt32()); Assert.Equal(1, mine.GetProperty("unconfirmed").GetInt32()); Assert.Equal(1, mine.GetProperty("requestsPending").GetInt32());
    }

    [Fact]
    public async Task Stocktake_and_maintenance_analytics_report_accuracy_differences_and_work()
    {
        var w = await NewWorld();
        var tags = new List<string>(); Guid first = default;
        for (var i = 0; i < 4; i++)
        {
            var id = await NewAsset(w, w.CatA, 2_000_000m, w.LocA); if (i == 0) first = id;
            tags.Add((await Get(w.Mgr, $"/api/assets/{id}")).GetProperty("tag").GetString()!);
        }
        var st = await Created(await w.Mgr.Post("/api/stocktakes", new { name = "Quarter count", locationId = w.LocA }));
        Assert.Equal(0, (await Get(w.Mgr, "/api/analytics/stocktake")).GetProperty("openProgressPercent").GetInt32());
        foreach (var t in tags.Take(3)) Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/stocktakes/{st}/count", new { tag = t })).StatusCode);
        Assert.Equal(75, (await Get(w.Mgr, "/api/analytics/stocktake")).GetProperty("openProgressPercent").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/stocktakes/{st}/finish-counting")).StatusCode);
        var missing = (await Get(w.Mgr, $"/api/stocktakes/{st}/items?filter=missing&pageSize=10")).GetProperty("data")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/items/{missing}/resolve", new { resolution = "Explained", note = "Lent to another site" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stocktakes/{st}/close")).StatusCode);

        var s = await Get(w.Mgr, "/api/analytics/stocktake");
        Assert.Equal(1, s.GetProperty("counts").GetInt32()); Assert.Equal(0, s.GetProperty("open").GetInt32()); Assert.Equal(75.0, s.GetProperty("latestAccuracy").GetDouble());
        Assert.Equal(1, Counts(s.GetProperty("differences"))["Missing"]); Assert.Equal(1, Counts(s.GetProperty("resolutions"))["Explained"]); Assert.Equal(1, s.GetProperty("accuracyPerCount").GetArrayLength());

        // maintenance: one corrective order that is overdue is impossible to create, so check open/priority/top assets
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post("/api/work-orders", new { assetId = first, title = "Check it " + i, priority = "High", dueDate = D(Today.AddDays(5)) })).StatusCode);
        var m = await Get(w.Mgr, "/api/analytics/maintenance");
        Assert.Equal(2, m.GetProperty("open").GetInt32()); Assert.Equal(2, Counts(m.GetProperty("byPriority"))["High"]); Assert.Equal(2m, m.GetProperty("createdPerMonth").EnumerateArray().Last().GetProperty("value").GetDecimal());
        Assert.Equal(2, m.GetProperty("topAssets")[0].GetProperty("value").GetInt32()); Assert.True(m.TryGetProperty("costPerMonth", out _));
        var cm = await Get(w.Cust, "/api/analytics/maintenance");
        Assert.False(cm.TryGetProperty("costPerMonth", out _)); Assert.False(cm.TryGetProperty("costByKind", out _));            // custodians never see costs
    }

    [Fact]
    public async Task Finance_analytics_show_book_value_depreciation_and_disposal_results_per_currency()
    {
        var w = await NewWorld();
        var a = await NewAsset(w, w.CatA, 12_000_000m, w.LocA, null, D(ThisMonth.AddMonths(-2)));
        await NewAsset(w, w.CatB, 3_000_000m, w.LocA);
        Assert.Equal(HttpStatusCode.OK, (await w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{a}/finance", new { method = "StraightLine", usefulLifeMonths = 12, residualValue = 0m, start = D(ThisMonth.AddMonths(-2)) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth) })).StatusCode);

        var f = await Get(w.Fin, "/api/analytics/finance");
        Assert.Equal(1, f.GetProperty("depreciating").GetInt32());
        var cur = f.GetProperty("currencies")[0];
        Assert.Equal("IDR", cur.GetProperty("currency").GetString()); Assert.Equal(15_000_000m, cur.GetProperty("cost").GetDecimal());
        Assert.Equal(3_000_000m, cur.GetProperty("accumulated").GetDecimal()); Assert.Equal(12_000_000m, cur.GetProperty("bookValue").GetDecimal());
        var dep = cur.GetProperty("depreciationPerMonth").EnumerateArray().ToList();
        Assert.Equal(12, dep.Count); Assert.Equal(1_000_000m, dep[^1].GetProperty("value").GetDecimal()); Assert.Equal(1_000_000m, dep[^3].GetProperty("value").GetDecimal()); Assert.Equal(0m, dep[^4].GetProperty("value").GetDecimal());
        var bv = cur.GetProperty("bookValueTrend").EnumerateArray().ToList();
        Assert.Equal(12_000_000m, bv[^1].GetProperty("value").GetDecimal()); Assert.Equal(15_000_000m, bv[^4].GetProperty("value").GetDecimal());   // before depreciation began
        Assert.Contains(f.GetProperty("bookValueByCategory").EnumerateArray(), x => x.GetProperty("label").GetString()!.StartsWith("Laptops"));
        Assert.Equal(0, f.GetProperty("closedMonths").GetInt32());
    }

    [Fact]
    public async Task One_organisation_never_sees_another_organisations_numbers()
    {
        var w1 = await NewWorld(); var w2 = await NewWorld();
        for (var i = 0; i < 3; i++) await NewAsset(w1, w1.CatA, 1_000_000m);
        Assert.Equal(3, (await Get(w1.Mgr, "/api/analytics/register")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await Get(w2.Mgr, "/api/analytics/register")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await Get(w2.Mgr, "/api/analytics/overview")).GetProperty("register").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Large_money_totals_do_not_break_the_analytics_or_get_clipped()
    {
        var w = await NewWorld();
        for (var i = 0; i < 11; i++)
        {
            var cat = await Created(await w.Mgr.Post("/api/asset-categories", new { name = "Big cat " + i, codePrefix = Prefix() }));
            await Created(await w.Mgr.Post("/api/assets", new { name = "Plant " + i, categoryId = cat, status = "InStock", acquisitionCost = 3_000_000_000m }));
        }
        var r = await Get(w.Mgr, "/api/analytics/register");                                                                    // eleven categories: the tail alone is over 2.1 billion
        Assert.Equal(33_000_000_000m, r.GetProperty("costByCurrency")[0].GetProperty("value").GetDecimal());
        var cats = r.GetProperty("costByCategory").EnumerateArray().ToList();
        Assert.Equal(8, cats.Count); Assert.Equal(3_000_000_000m, cats[0].GetProperty("value").GetDecimal());                   // not squeezed into a 32-bit number
        Assert.Equal(12_000_000_000m, cats[^1].GetProperty("value").GetDecimal());                                              // "Other": four categories
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Get("/api/analytics/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Fin.Get("/api/analytics/finance")).StatusCode);
    }
}
