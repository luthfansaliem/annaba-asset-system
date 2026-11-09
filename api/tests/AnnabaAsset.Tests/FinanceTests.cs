using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Depreciation policy, the monthly run, period locking and disposals (PRD FIN-001…006). Every test has its own organisation because periods are per organisation.</summary>
[Collection("db")]
public sealed class FinanceTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private DateOnly ThisMonth => new(Today.Year, Today.Month, 1);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static string Prefix() => "F" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(TestBrowser Mgr, TestBrowser Fin, TestBrowser Fin2, TestBrowser Auditor, TestBrowser Plain, Guid Tenant, Guid Cat);

    private async Task<TestBrowser> LoginIn(Guid tenant, string role)
    {
        var email = $"fn{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
            var hasher = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>(scope.ServiceProvider);
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Fin " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return b;
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "fn" + tenant.ToString("N")[..8], Name = "Finance org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var mgr = await LoginIn(tenant, "asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Fin cat", codePrefix = Prefix() }));
        return new World(mgr, await LoginIn(tenant, "finance_controller"), await LoginIn(tenant, "finance_controller"), await LoginIn(tenant, "security_auditor"), await LoginIn(tenant, "user"), tenant, cat);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<JsonElement> Get(TestBrowser b, string url) => await (await b.Get(url)).Body();
    private static async Task<Guid> NewAsset(World w, decimal? cost, string name = "Machine") => await Created(await w.Mgr.Post("/api/assets", new { name = name + " " + Guid.NewGuid().ToString("N")[..4], categoryId = w.Cat, status = "InStock", acquisitionCost = cost }));
    private async Task SetPolicy(World w, Guid asset, string method, int life, decimal residual, DateOnly start)
    {
        var res = await w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{asset}/finance", new { method, usefulLifeMonths = life, residualValue = residual, start = D(start) });
        Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
    }
    private static async Task<HttpResponseMessage> Move(TestBrowser b, Guid asset, string to, string? reason = null)
    {
        var v = (await Get(b, $"/api/assets/{asset}")).GetProperty("version").GetInt32();
        return await b.Post($"/api/assets/{asset}/status", new { to, reason, version = v });
    }
    private static async Task<JsonElement> Run(TestBrowser b, DateOnly? period = null) => await (await b.Post("/api/finance/depreciation/run", new { period = period is null ? null : D(period.Value) })).Body();

    [Fact]
    public async Task Policy_needs_a_cost_respects_the_threshold_and_locks_once_depreciation_has_started()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 12_000_000m); var noCost = await NewAsset(w, null);
        var put = (string m, int? life, decimal? resid, string? start) => w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{a}/finance", new { method = m, usefulLifeMonths = life, residualValue = resid, start });

        Assert.Equal((HttpStatusCode)422, (await w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{noCost}/finance", new { method = "StraightLine", usefulLifeMonths = 12, residualValue = 0m, start = D(ThisMonth) })).StatusCode); // no cost recorded
        Assert.Equal((HttpStatusCode)422, (await put("Bogus", 12, 0m, D(ThisMonth))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await put("StraightLine", 0, 0m, D(ThisMonth))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await put("StraightLine", 12, -1m, D(ThisMonth))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await put("StraightLine", 12, 99_999_999m, D(ThisMonth))).StatusCode);   // residual above cost
        Assert.Equal((HttpStatusCode)422, (await put("StraightLine", 12, 0m, null)).StatusCode);

        // a threshold above the cost leaves the asset out of depreciation
        Assert.Equal(HttpStatusCode.OK, (await w.Fin.SendAsync(HttpMethod.Put, "/api/finance/settings", new { capitalizationThreshold = 20_000_000m, defaultMethod = "StraightLine" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await put("StraightLine", 12, 0m, D(ThisMonth))).StatusCode);
        await w.Fin.SendAsync(HttpMethod.Put, "/api/finance/settings", new { capitalizationThreshold = 5_000_000m, defaultMethod = "StraightLine" });

        var ok = await put("StraightLine", 12, 1_200_000m, D(ThisMonth.AddMonths(-1).AddDays(14)));                   // any day in the month
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var f = await Get(w.Fin, $"/api/assets/{a}/finance");
        Assert.True(f.GetProperty("eligible").GetBoolean()); Assert.Equal(D(ThisMonth.AddMonths(-1)), f.GetProperty("start").GetString()); Assert.Equal(900_000m, f.GetProperty("nextAmount").GetDecimal());
        Assert.Equal(12_000_000m, f.GetProperty("bookValue").GetDecimal());

        await Run(w.Fin);
        Assert.Equal(HttpStatusCode.Conflict, (await put("None", null, null, null)).StatusCode);                        // locked after the first entry
        Assert.True((await Get(w.Fin, $"/api/assets/{a}/finance")).GetProperty("policyLocked").GetBoolean());
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(x => x.TenantId == w.Tenant && x.Action == "asset.finance_policy").ToListAsync()));
    }

    [Fact]
    public async Task The_run_writes_each_month_once_catches_up_earlier_months_and_is_safe_to_repeat()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 12_000_000m); var small = await NewAsset(w, 1_000_000m, "Stapler");
        await w.Fin.SendAsync(HttpMethod.Put, "/api/finance/settings", new { capitalizationThreshold = 5_000_000m, defaultMethod = "StraightLine" });
        await SetPolicy(w, a, "StraightLine", 12, 0m, ThisMonth.AddMonths(-3));
        Assert.Equal((HttpStatusCode)422, (await w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{small}/finance", new { method = "StraightLine", usefulLifeMonths = 12, residualValue = 0m, start = D(ThisMonth) })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await w.Mgr.Post("/api/finance/depreciation/run", new { })).StatusCode);                      // managers don't run depreciation
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth.AddMonths(1)) })).StatusCode); // not the future

        var r1 = await Run(w.Fin);
        Assert.Equal(4, r1.GetProperty("created").GetInt32()); Assert.Equal(1, r1.GetProperty("assets").GetInt32());                         // 3 months back + this one
        var again = await Run(w.Fin); Assert.Equal(0, again.GetProperty("created").GetInt32());                                               // repeating changes nothing
        var parallel = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => w.Fin.Post("/api/finance/depreciation/run", new { })));
        Assert.All(parallel, r => Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict));
        Assert.Equal(4, await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().CountAsync(e => e.TenantId == w.Tenant)));          // never duplicated

        var page = await Get(w.Fin, $"/api/finance/depreciation?period={D(ThisMonth)}");
        Assert.Equal(1, page.GetProperty("total").GetInt32()); Assert.Equal(1_000_000m, page.GetProperty("totalAmount").GetDecimal());
        var row = page.GetProperty("data")[0]; Assert.Equal(4_000_000m, row.GetProperty("accumulatedAfter").GetDecimal()); Assert.Equal(8_000_000m, row.GetProperty("bookValueAfter").GetDecimal());
        Assert.Equal(8_000_000m, (await Get(w.Fin, $"/api/assets/{a}/finance")).GetProperty("bookValue").GetDecimal());
        var fs = await Get(w.Fin, "/api/finance/summary"); Assert.Equal(1, fs.GetProperty("depreciating").GetInt32()); Assert.Equal(1, fs.GetProperty("belowThreshold").GetInt32());
        var tot = fs.GetProperty("totals")[0]; Assert.Equal(13_000_000m, tot.GetProperty("cost").GetDecimal()); Assert.Equal(4_000_000m, tot.GetProperty("accumulated").GetDecimal()); Assert.Equal(9_000_000m, tot.GetProperty("bookValue").GetDecimal());

        var csv = await (await w.Fin.Get($"/api/finance/depreciation/export?period={D(ThisMonth)}")).Content.ReadAsStringAsync();
        Assert.Contains("book_value", csv.Split('\n')[0]); Assert.Contains("8000000", csv); Assert.Equal(2, csv.TrimEnd().Split('\n').Length);
        // the book value is also finance-only data
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Plain.Get("/api/finance/depreciation")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Get($"/api/assets/{a}/finance")).StatusCode);                              // managers may read book values
        Assert.Equal(HttpStatusCode.OK, (await w.Auditor.Get("/api/finance/depreciation")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Auditor.Post("/api/finance/depreciation/run", new { })).StatusCode);
    }

    [Fact]
    public async Task A_closed_month_never_changes()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 6_000_000m);
        await SetPolicy(w, a, "StraightLine", 6, 0m, ThisMonth.AddMonths(-2));
        Assert.Equal(HttpStatusCode.Conflict, (await w.Fin.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-2))}/close", new { })).StatusCode);   // nothing run yet
        await Run(w.Fin);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Fin.Post($"/api/finance/periods/{D(ThisMonth)}/close", new { })).StatusCode);              // the current month hasn't ended
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Mgr.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-2))}/close", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Fin.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-2))}/close", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Fin.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-2))}/close", new { })).StatusCode);   // already closed
        Assert.Equal(HttpStatusCode.Conflict, (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth.AddMonths(-2)) })).StatusCode); // can't run a closed month
        Assert.Equal("Closed", (await Get(w.Fin, $"/api/finance/depreciation?period={D(ThisMonth.AddMonths(-2))}")).GetProperty("periodStatus").GetString());

        // an asset that should have been depreciated in the closed month is NOT back-filled into it
        var late = await NewAsset(w, 6_000_000m, "Late");
        await SetPolicy(w, late, "StraightLine", 6, 0m, ThisMonth.AddMonths(-2));
        var r = await Run(w.Fin);
        Assert.Equal(2, r.GetProperty("created").GetInt32()); Assert.Equal(1, r.GetProperty("skippedClosed").GetInt32());
        Assert.Equal(1, await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().CountAsync(e => e.TenantId == w.Tenant && e.AssetId == a && e.Period == ThisMonth.AddMonths(-2))));
        Assert.Equal(0, await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().CountAsync(e => e.TenantId == w.Tenant && e.AssetId == late && e.Period == ThisMonth.AddMonths(-2))));
        var periods = await Get(w.Fin, "/api/finance/periods");
        Assert.Contains(periods.EnumerateArray(), p => p.GetProperty("status").GetString() == "Closed");
    }

    [Fact]
    public async Task A_mistake_in_a_closed_month_is_fixed_with_a_signed_correction_in_the_open_month()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 6_000_000m);
        await SetPolicy(w, a, "StraightLine", 6, 0m, ThisMonth.AddMonths(-2));
        await Run(w.Fin);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Fin.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-2))}/close", new { })).StatusCode);
        var url = $"/api/assets/{a}/finance/adjustments";
        object Body(DateOnly? corrects, decimal? amount, string reason = "Wrong useful life used for this month") => new { correctsPeriod = corrects is null ? null : D(corrects.Value), amount, reason };

        // only finance may post one, and only against a closed month in which the asset was depreciated
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Mgr.Post(url, Body(ThisMonth.AddMonths(-2), 1000m))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post(url, Body(ThisMonth.AddMonths(-1), 1000m))).StatusCode);      // that month is still open
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post(url, Body(ThisMonth.AddMonths(-9), 1000m))).StatusCode);      // not a closed month
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post(url, Body(null, 1000m))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post(url, Body(ThisMonth.AddMonths(-2), 0m))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post(url, Body(ThisMonth.AddMonths(-2), 1000m, "short"))).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post(url, Body(ThisMonth.AddMonths(-2), -9_000_000m))).StatusCode); // takes back more than was booked
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post(url, Body(ThisMonth.AddMonths(-2), 6_000_000m))).StatusCode);  // would depreciate past the cost

        var ok = await w.Fin.Post(url, Body(ThisMonth.AddMonths(-2), 250_000m));
        Assert.True(ok.StatusCode == HttpStatusCode.Created, await ok.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Created, (await w.Fin.Post(url, Body(ThisMonth.AddMonths(-2), -100_000m))).StatusCode);

        // the closed month itself is untouched; the correction is booked in the current month and counts in the totals
        Assert.Equal(1_000_000m, await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && e.AssetId == a && e.Period == ThisMonth.AddMonths(-2)).Select(e => e.Amount).SingleAsync()));
        var rows = (await Get(w.Fin, "/api/finance/adjustments")).EnumerateArray().ToList();
        Assert.Equal(2, rows.Count); Assert.All(rows, r => Assert.Equal(D(ThisMonth), r.GetProperty("period").GetString()));
        Assert.Equal(2, (await Get(w.Fin, url)).GetArrayLength());
        var fin = await Get(w.Fin, $"/api/assets/{a}/finance");
        Assert.Equal(150_000m, fin.GetProperty("adjustments").GetDecimal()); Assert.Equal(3_150_000m, fin.GetProperty("accumulated").GetDecimal()); Assert.Equal(2_850_000m, fin.GetProperty("bookValue").GetDecimal());
        Assert.Equal(3_150_000m, (await Get(w.Fin, "/api/finance/summary")).GetProperty("totals")[0].GetProperty("accumulated").GetDecimal());
        var csv = await (await w.Fin.Get($"/api/finance/depreciation/export?period={D(ThisMonth)}")).Content.ReadAsStringAsync();
        Assert.Contains($"Adjustment of {ThisMonth.AddMonths(-2):yyyy-MM}", csv);

        // it leaves a trail, and once posted it can't be edited or removed, even by direct SQL
        Assert.Contains("depreciation_adjusted", (await Get(w.Mgr, $"/api/assets/{a}/events")).EnumerateArray().Select(e => e.GetProperty("type").GetString()));
        Assert.Equal(2, await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().CountAsync(e => e.TenantId == w.Tenant && e.Action == "finance.depreciation_adjust")));
        foreach (var sql in new[] { "UPDATE depreciation_adjustments SET amount = 0", "DELETE FROM depreciation_adjustments", "TRUNCATE depreciation_adjustments" })
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => _seed.Db(async db => await db.Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains("append-only", ex.ToString());
        }
    }

    [Fact]
    public async Task Later_months_shrink_so_a_correction_never_pushes_total_depreciation_past_cost_less_residual()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 3_000_000m);
        await SetPolicy(w, a, "StraightLine", 3, 0m, ThisMonth.AddMonths(-2));
        await Run(w.Fin, ThisMonth.AddMonths(-1));                                                       // two of the three months are booked
        Assert.Equal(HttpStatusCode.NoContent, (await w.Fin.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-2))}/close", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await w.Fin.Post($"/api/assets/{a}/finance/adjustments", new { correctsPeriod = D(ThisMonth.AddMonths(-2)), amount = 250_000m, reason = "Part of the cost was booked late" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Post($"/api/assets/{a}/finance/adjustments", new { correctsPeriod = D(ThisMonth.AddMonths(-2)), amount = 800_000m, reason = "Would pass the cost" })).StatusCode);

        await Run(w.Fin);                                                                                // the last month takes only what is left
        Assert.Equal(750_000m, await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && e.AssetId == a && e.Period == ThisMonth).Select(e => e.Amount).SingleAsync()));
        var fin = await Get(w.Fin, $"/api/assets/{a}/finance");
        Assert.Equal(3_000_000m, fin.GetProperty("accumulated").GetDecimal()); Assert.Equal(0m, fin.GetProperty("bookValue").GetDecimal());
    }

    [Fact]
    public async Task Fiscal_depreciation_is_set_per_asset_reported_per_year_next_to_the_commercial_figures_and_exported()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 48_000_000m, "Server");
        var put = (object body, TestBrowser? who = null) => (who ?? w.Fin).SendAsync(HttpMethod.Put, $"/api/assets/{a}/finance/fiscal", body);
        var start = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-2);
        await SetPolicy(w, a, "StraightLine", 24, 0m, start);                                                  // commercial: 24 months, 2,000,000 a month

        Assert.Equal(HttpStatusCode.Forbidden, (await put(new { group = "Group1", method = "StraightLine" }, w.Mgr)).StatusCode);   // finance managers only
        Assert.Equal((HttpStatusCode)422, (await put(new { group = "Group9", method = "StraightLine" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await put(new { group = "Group1", method = "Bogus" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await put(new { group = "BuildingPermanent", method = "DecliningBalance" })).StatusCode);   // buildings are straight line only
        var noCost = await NewAsset(w, null, "Free");
        Assert.Equal((HttpStatusCode)422, (await w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{noCost}/finance/fiscal", new { group = "Group1", method = "StraightLine" })).StatusCode);

        var ok = await put(new { group = "Group1", method = "DecliningBalance" });
        Assert.True(ok.StatusCode == HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        var fin = await Get(w.Fin, $"/api/assets/{a}/finance");
        Assert.Equal("Group1", fin.GetProperty("fiscalGroup").GetString()); Assert.Equal("DecliningBalance", fin.GetProperty("fiscalMethod").GetString());
        Assert.Equal(6_000_000m, fin.GetProperty("fiscalAccumulated").GetDecimal());                          // three months at 2,000,000 (the start month and the two after it)

        await Run(w.Fin);                                                                                       // commercial: three months booked
        var rep = await Get(w.Fin, $"/api/finance/fiscal?year={start.Year}");
        var row = rep.GetProperty("rows").EnumerateArray().First(r => r.GetProperty("assetId").GetGuid() == a);
        var fiscalThisYear = row.GetProperty("fiscalForYear").GetDecimal();
        Assert.True(fiscalThisYear > 0 && fiscalThisYear % 2_000_000m == 0, fiscalThisYear.ToString());      // whole months at 2,000,000 each
        Assert.Equal(48_000_000m, row.GetProperty("cost").GetDecimal());
        Assert.Equal(fiscalThisYear - row.GetProperty("commercialForYear").GetDecimal(), row.GetProperty("difference").GetDecimal());
        Assert.Equal(48_000_000m - row.GetProperty("fiscalAccumulated").GetDecimal(), row.GetProperty("fiscalBookValue").GetDecimal());
        Assert.Equal(fiscalThisYear, rep.GetProperty("totals")[0].GetProperty("fiscalForYear").GetDecimal());

        // a year before the asset started has nothing; a bad year is refused; people without finance access cannot read it
        Assert.DoesNotContain((await Get(w.Fin, $"/api/finance/fiscal?year={start.Year - 3}")).GetProperty("rows").EnumerateArray(), r => r.GetProperty("assetId").GetGuid() == a);
        Assert.Equal((HttpStatusCode)422, (await w.Fin.Get("/api/finance/fiscal?year=1800")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Plain.Get($"/api/finance/fiscal?year={start.Year}")).StatusCode);
        var csv = await (await w.Fin.Get($"/api/finance/fiscal/export?year={start.Year}")).Content.ReadAsStringAsync();
        Assert.Contains("fiscal_depreciation", csv); Assert.Contains("Group1", csv);
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && (e.Action == "asset.fiscal_policy" || e.Action == "finance.fiscal_export")).ToListAsync()));

        // taking the group away removes the asset from the report
        Assert.Equal(HttpStatusCode.OK, (await put(new { group = "None" })).StatusCode);
        Assert.DoesNotContain((await Get(w.Fin, $"/api/finance/fiscal?year={start.Year}")).GetProperty("rows").EnumerateArray(), r => r.GetProperty("assetId").GetGuid() == a);
    }

    [Fact]
    public async Task A_disposal_needs_a_second_person_stops_depreciation_and_records_the_gain_or_loss()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 12_000_000m);
        await SetPolicy(w, a, "StraightLine", 12, 0m, ThisMonth.AddMonths(-3));
        await Run(w.Fin);                                                                                                 // 4 months = 4,000,000 accumulated

        var req = new { kind = "Sold", date = D(Today), proceeds = 9_000_000m, note = "Sold to a staff member" };
        Assert.Equal((HttpStatusCode)409, (await w.Mgr.Post($"/api/assets/{a}/disposal", req)).StatusCode);              // not pending disposal yet
        Assert.Equal(HttpStatusCode.NoContent, (await Move(w.Mgr, a, "PendingDisposal", "Replaced by a newer unit")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/assets/{a}/disposal", new { kind = "Gifted", date = D(Today), proceeds = 0m })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/assets/{a}/disposal", new { kind = "Sold", date = D(Today.AddDays(5)), proceeds = 0m })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Mgr.Post($"/api/assets/{a}/disposal", new { kind = "Sold", date = D(Today), proceeds = -1m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Plain.Post($"/api/assets/{a}/disposal", req)).StatusCode);
        var created = await w.Mgr.Post($"/api/assets/{a}/disposal", req); Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Body()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/assets/{a}/disposal", req)).StatusCode);          // one open request

        // the requester doesn't hold the approval permission
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Mgr.Post($"/api/disposals/{id}/approve", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await w.Fin.Post($"/api/disposals/{id}/approve", new { note = "OK" })).StatusCode);
        var asset = await Get(w.Fin, $"/api/assets/{a}"); Assert.Equal("Disposed", asset.GetProperty("status").GetString());
        var list = (await Get(w.Fin, "/api/disposals?status=Approved")).GetProperty("data");
        Assert.Equal(8_000_000m, list[0].GetProperty("bookValue").GetDecimal());                                         // 12,000,000 − 4 × 1,000,000
        Assert.Equal(1_000_000m, list[0].GetProperty("gainLoss").GetDecimal());                                           // 9,000,000 received − 8,000,000 book value
        Assert.Equal(HttpStatusCode.Conflict, (await w.Fin.Post($"/api/disposals/{id}/approve", new { })).StatusCode);

        // out of the books: no more depreciation, no policy changes, no more hand-outs
        await Run(w.Fin2); Assert.Equal(4, await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().CountAsync(e => e.TenantId == w.Tenant && e.AssetId == a)));
        Assert.Equal(HttpStatusCode.Conflict, (await w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{a}/finance", new { method = "None" })).StatusCode);
        Assert.Contains("disposed", (await Get(w.Mgr, $"/api/assets/{a}/events")).EnumerateArray().Select(e => e.GetProperty("type").GetString()));
        foreach (var action in new[] { "disposal.request", "disposal.approve" }) Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(x => x.TenantId == w.Tenant && x.Action == action).ToListAsync()));
    }

    [Fact]
    public async Task Rejecting_leaves_the_asset_pending_and_a_requester_with_approval_rights_still_cannot_approve_their_own()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 3_000_000m);
        await Move(w.Mgr, a, "PendingDisposal", "Broken beyond repair");
        var id = (await (await w.Mgr.Post($"/api/assets/{a}/disposal", new { kind = "Scrapped", date = D(Today), proceeds = 0m })).Body()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await w.Fin.Post($"/api/disposals/{id}/reject", new { note = "Check with the vendor first" })).StatusCode);
        Assert.Equal("PendingDisposal", (await Get(w.Mgr, $"/api/assets/{a}")).GetProperty("status").GetString());
        Assert.Equal("Rejected", (await Get(w.Fin, "/api/disposals?status=all")).GetProperty("data")[0].GetProperty("status").GetString());
        // a new request is possible after a rejection
        Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post($"/api/assets/{a}/disposal", new { kind = "Scrapped", date = D(Today), proceeds = 0m })).StatusCode);

        // someone who both requests and approves still can't decide their own request
        var both = await _seed.RoleAsync("both-" + Prefix(), "assets.read", "assets.create", "assets.update", "disposal.request", "disposal.approve");
        var u = await _seed.UserAsync(role: both.Key); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password);
        var defaultMgr = TestBrowser.Create(fx.Factory); var dm = await _seed.UserAsync(role: "asset_manager"); await defaultMgr.LoginAsync(dm.Email, Seed.Password);
        var cat = await Created(await defaultMgr.Post("/api/asset-categories", new { name = "Own cat " + Prefix(), codePrefix = Prefix() }));
        var mine = await Created(await b.Post("/api/assets", new { name = "Own asset", categoryId = cat }));
        Assert.Equal(HttpStatusCode.NoContent, (await Move(b, mine, "PendingDisposal", "Obsolete stock")).StatusCode);
        var rid = (await (await b.Post($"/api/assets/{mine}/disposal", new { kind = "Scrapped", date = D(Today), proceeds = 0m })).Body()).GetProperty("id").GetGuid();
        var self = await b.Post($"/api/disposals/{rid}/approve", new { });
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode); Assert.Contains("own request", await self.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Finance_data_stays_inside_the_organisation()
    {
        var w = await NewWorld(); var a = await NewAsset(w, 12_000_000m); await SetPolicy(w, a, "StraightLine", 12, 0m, ThisMonth); await Run(w.Fin);
        var other = await NewWorld();
        Assert.Equal(HttpStatusCode.NotFound, (await other.Fin.Get($"/api/assets/{a}/finance")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{a}/finance", new { method = "None" })).StatusCode);
        Assert.Equal(0, (await Get(other.Fin, $"/api/finance/depreciation?period={D(ThisMonth)}")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await Get(other.Fin, "/api/finance/summary")).GetProperty("depreciating").GetInt32());
    }
}
