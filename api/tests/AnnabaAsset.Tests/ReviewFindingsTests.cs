using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Regression tests for an outside review: figures that must reconcile, finance steps that must take turns, exports that must never be cut short, and money that must not be added across currencies.</summary>
[Collection("db")]
public sealed class ReviewFindingsTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private DateOnly ThisMonth => new(Today.Year, Today.Month, 1);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static string Prefix() => "V" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(Guid Tenant, TestBrowser Mgr, TestBrowser Fin, TestBrowser Fin2, Guid Cat);

    private async Task<TestBrowser> LoginIn(Guid tenant, string role)
    {
        var email = $"rv{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Reviewed " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return b;
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "rv" + tenant.ToString("N")[..8], Name = "Review org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var mgr = await LoginIn(tenant, "asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Review cat", codePrefix = Prefix() }));
        return new World(tenant, mgr, await LoginIn(tenant, "finance_controller"), await LoginIn(tenant, "finance_controller"), cat);
    }
    private static async Task<JsonElement> Get(TestBrowser b, string url) => await (await b.Get(url)).Body();
    private async Task<Guid> NewAsset(World w, decimal cost, string currency = "IDR")
        => await Created(await w.Mgr.Post("/api/assets", new { name = "Machine " + Guid.NewGuid().ToString("N")[..4], categoryId = w.Cat, status = "InStock", acquisitionCost = cost, currency }));
    private async Task Policy(World w, Guid asset, int life, DateOnly start)
        => Assert.Equal(HttpStatusCode.OK, (await w.Fin.SendAsync(HttpMethod.Put, $"/api/assets/{asset}/finance", new { method = "StraightLine", usefulLifeMonths = life, residualValue = 0m, start = D(start) })).StatusCode);

    // ───────── 1: what is on the books is what is accumulated ─────────
    [Fact]
    public async Task A_month_skipped_because_it_is_closed_is_not_counted_as_booked_so_every_screen_agrees()
    {
        var w = await NewWorld();
        var first = await NewAsset(w, 6_000_000m); await Policy(w, first, 6, ThisMonth.AddMonths(-2));
        Assert.Equal(HttpStatusCode.OK, (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth) })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Fin.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-2))}/close", new { })).StatusCode);

        // a second asset whose schedule starts in the month that is already closed
        var late = await NewAsset(w, 6_000_000m); await Policy(w, late, 6, ThisMonth.AddMonths(-2));
        var run = await (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth) })).Body();
        Assert.Equal(1, run.GetProperty("skippedClosed").GetInt32());

        var entries = await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && e.AssetId == late).OrderBy(e => e.Period).ToListAsync());
        Assert.Equal(2, entries.Count);                                                                          // the closed month got nothing
        Assert.Equal(1_000_000m, entries[0].AccumulatedAfter); Assert.Equal(2_000_000m, entries[1].AccumulatedAfter);   // accumulated = what was really booked
        Assert.Equal(entries.Sum(e => e.Amount), entries[^1].AccumulatedAfter);
        var fin = await Get(w.Fin, $"/api/assets/{late}/finance");
        Assert.Equal(2_000_000m, fin.GetProperty("accumulated").GetDecimal()); Assert.Equal(4_000_000m, fin.GetProperty("bookValue").GetDecimal());

        // the company summary adds up exactly the entries that exist
        var all = await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant).SumAsync(e => e.Amount));
        Assert.Equal(all, (await Get(w.Fin, "/api/finance/summary")).GetProperty("totals")[0].GetProperty("accumulated").GetDecimal());
    }

    // ───────── 2: run, close and disposal take turns ─────────
    [Fact]
    public async Task Closing_a_month_and_running_depreciation_wait_for_each_other()
    {
        var w = await NewWorld();
        var a = await NewAsset(w, 6_000_000m); await Policy(w, a, 6, ThisMonth.AddMonths(-2));
        Assert.Equal(HttpStatusCode.OK, (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth.AddMonths(-1)) })).StatusCode);

        // hold the organisation's finance lock the way a run in progress would
        await using var conn = new NpgsqlConnection(fx.AdminConnectionString); await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@k, 0))", conn, tx)) { cmd.Parameters.AddWithValue("k", "finance:" + w.Tenant); await cmd.ExecuteNonQueryAsync(); }

        var close = Task.Run(() => w.Fin.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-1))}/close", new { }));
        var run = Task.Run(() => w.Fin2.Post("/api/finance/depreciation/run", new { period = D(ThisMonth) }));
        await Task.Delay(1500);
        Assert.False(close.IsCompleted); Assert.False(run.IsCompleted);                                            // both are waiting their turn

        await tx.CommitAsync();                                                                                    // the "run in progress" finishes
        Assert.Equal(HttpStatusCode.NoContent, (await close).StatusCode); Assert.Equal(HttpStatusCode.OK, (await run).StatusCode);
        Assert.Contains("Closed", (await Get(w.Fin, "/api/finance/periods")).EnumerateArray().Select(p => p.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Simultaneous_runs_and_closes_never_leave_a_closed_month_with_a_late_entry()
    {
        for (var round = 0; round < 3; round++)
        {
            var w = await NewWorld();
            var a = await NewAsset(w, 6_000_000m); await Policy(w, a, 6, ThisMonth.AddMonths(-2));
            Assert.Equal(HttpStatusCode.OK, (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth.AddMonths(-1)) })).StatusCode);
            var b = await NewAsset(w, 6_000_000m); await Policy(w, b, 6, ThisMonth.AddMonths(-1));              // has no entry for last month yet
            var results = await Task.WhenAll(Task.Run(() => w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth) })), Task.Run(() => w.Fin2.Post($"/api/finance/periods/{D(ThisMonth.AddMonths(-1))}/close", new { })));
            Assert.All(results, r => Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent, r.StatusCode.ToString()));
            // whichever went first, the books are consistent: if last month is closed, b either has its entry from before the close or was skipped, and a second run changes nothing
            var again = await (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth) })).Body();
            Assert.Equal(0, again.GetProperty("created").GetInt32());
            var entries = await _seed.Db(db => db.DepreciationEntries.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && e.AssetId == b).OrderBy(e => e.Period).ToListAsync());
            Assert.Equal(entries.Sum(e => e.Amount), entries[^1].AccumulatedAfter);
        }
    }

    // ───────── 5: no sums across currencies ─────────
    [Fact]
    public async Task Period_totals_are_kept_per_currency()
    {
        var w = await NewWorld();
        var idr = await NewAsset(w, 12_000_000m, "IDR"); var usd = await NewAsset(w, 1_200m, "USD");
        await Policy(w, idr, 12, ThisMonth); await Policy(w, usd, 12, ThisMonth);
        Assert.Equal(HttpStatusCode.OK, (await w.Fin.Post("/api/finance/depreciation/run", new { period = D(ThisMonth) })).StatusCode);

        var page = await Get(w.Fin, $"/api/finance/depreciation?period={D(ThisMonth)}");
        Assert.Equal(JsonValueKind.Null, page.GetProperty("totalAmount").ValueKind);                                // no meaningless combined number
        var totals = page.GetProperty("totals").EnumerateArray().ToDictionary(t => t.GetProperty("currency").GetString()!, t => t.GetProperty("amount").GetDecimal());
        Assert.Equal(1_000_000m, totals["IDR"]); Assert.Equal(100m, totals["USD"]);
        var period = (await Get(w.Fin, "/api/finance/periods")).EnumerateArray().First();
        Assert.Equal(JsonValueKind.Null, period.GetProperty("amount").ValueKind); Assert.Equal(2, period.GetProperty("amounts").GetArrayLength());
    }

    // ───────── 3: exports are complete or refused ─────────
    private async Task SeedEvents(World w, int count)
    {
        var asset = await NewAsset(w, 1_000_000m);
        await _seed.Db(async db => await db.Database.ExecuteSqlAsync($@"INSERT INTO asset_events (tenant_id, asset_id, ts, actor_label, type) SELECT {w.Tenant}, {asset}, now(), 'bulk test', 'checked_out' FROM generate_series(1, {count})"));
    }
    private static string Window => $"from={DateTime.UtcNow.AddDays(-1):yyyy-MM-dd}&to={DateTime.UtcNow.AddDays(1):yyyy-MM-dd}";

    [Fact]
    public async Task A_report_csv_holds_every_row_even_when_the_screen_shows_only_the_first_few_thousand()
    {
        var w = await NewWorld(); await SeedEvents(w, 5_200);
        var screen = await Get(w.Mgr, $"/api/reports/movements?{Window}");
        Assert.True(screen.GetProperty("truncated").GetBoolean()); Assert.Equal(5_000, screen.GetProperty("rows").GetArrayLength());       // the screen says it is cut
        var csv = await (await w.Mgr.Get($"/api/reports/movements/csv?{Window}")).Content.ReadAsStringAsync();
        Assert.True(csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length >= 5_201);                                                // the file is complete
    }

    [Fact]
    public async Task A_report_csv_too_big_to_be_complete_is_refused_instead_of_cut_short()
    {
        var w = await NewWorld(); await SeedEvents(w, 100_300);
        var res = await w.Mgr.Get($"/api/reports/movements/csv?{Window}");
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode); Assert.Contains("exported complete", await res.Content.ReadAsStringAsync());
    }

    // ───────── 4: transfers are movements ─────────
    [Fact]
    public async Task The_movements_report_includes_transfers_between_people()
    {
        var w = await NewWorld();
        var asset = await NewAsset(w, 3_000_000m);
        Guid A = default, B = default;
        await _seed.Db(async db =>
        {
            var now = fx.Clock.UtcNow; var role = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == w.Tenant && x.Key == "user");
            using var scope = fx.Factory.Services.CreateScope(); var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            User Make(string n) { var u = new User { TenantId = w.Tenant, Email = $"{n.ToLowerInvariant()}{Guid.NewGuid():N}@test.local", Name = n, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now }; u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile(); u.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedAt = now }); db.Users.Add(u); return u; }
            var ua = Make("Alpha"); var ub = Make("Beta"); await db.SaveChangesAsync(); A = ua.Id; B = ub.Id; return 0;
        });
        var v = (await Get(w.Mgr, $"/api/assets/{asset}")).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{asset}/check-out", new { holderUserId = A, version = v })).StatusCode);
        v = (await Get(w.Mgr, $"/api/assets/{asset}")).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{asset}/transfer", new { toUserId = B, version = v })).StatusCode);
        var rows = (await Get(w.Mgr, $"/api/reports/movements?{Window}")).GetProperty("rows").EnumerateArray().Select(r => r[3].GetString()).ToList();
        Assert.Contains("transferred", rows); Assert.Contains("checked_out", rows);
    }

    [Fact]
    public async Task Readiness_is_open_without_the_proxy_key_and_reports_a_migrated_database_as_ready()
    {
        var b = TestBrowser.Create(fx.Factory); b.SendProxyKey = false;
        var res = await b.Get("/health/ready");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("ready", (await res.Body()).GetProperty("status").GetString());
    }
}
