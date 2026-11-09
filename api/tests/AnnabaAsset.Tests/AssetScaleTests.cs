using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;
using Xunit.Abstractions;

namespace AnnabaAsset.Tests;

/// <summary>
/// Sanity check for PRD NFR-PERF at volume. The size comes from ASSET_SCALE_ROWS (default 20,000 so everyday runs stay quick; use 100000 to check the PRD target).
/// The limits are deliberately generous — the numbers printed in the output are what matter when tuning.
/// </summary>
[Collection("db")]
public sealed class AssetScaleTests(PostgresFixture fx, ITestOutputHelper output)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);

    [Fact]
    public async Task The_register_stays_fast_with_many_assets()
    {
        var rows = int.TryParse(Environment.GetEnvironmentVariable("ASSET_SCALE_ROWS"), out var n) ? n : 20_000;
        var u = await _seed.UserAsync(role: "asset_manager"); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password);
        var cat = (await (await b.Post("/api/asset-categories", new { name = "Scale cat", codePrefix = "SC" + Guid.NewGuid().ToString("N")[..3].ToUpperInvariant() })).Body()).GetProperty("id").GetGuid();
        var tenant = Tenant.DefaultId;
        var sw = Stopwatch.StartNew();
        await _seed.Db(async db => await db.Database.ExecuteSqlAsync($@"
            INSERT INTO assets (id, tenant_id, tag, name, category_id, stage, status, currency, custom_fields_json, version, created_at, updated_at, depreciation_method, residual_value, acquisition_cost)
            SELECT gen_random_uuid(), {tenant}, 'SCALE-' || {Guid.NewGuid().ToString("N")[..6]} || '-' || g, 'Scale asset ' || g || CASE WHEN g % 97 = 0 THEN ' needle' ELSE '' END, {cat}, 'Operational',
                   CASE WHEN g % 3 = 0 THEN 'InUse' ELSE 'InStock' END, 'IDR', '{{}}', 1, now() - (g || ' seconds')::interval, now(), 'None', 0, (g % 1000) * 1000
            FROM generate_series(1, {rows}) g"));
        await _seed.Db(async db => await db.Database.ExecuteSqlRawAsync("ANALYZE assets")); // a real database has statistics by the time it holds this many rows
        output.WriteLine($"seeded {rows} assets in {sw.ElapsedMilliseconds} ms");

        async Task<long> Time(string name, string url)
        {
            var times = new List<long>();
            for (var i = 0; i < 7; i++) { sw.Restart(); var res = await b.Get(url); times.Add(sw.ElapsedMilliseconds); Assert.Equal(HttpStatusCode.OK, res.StatusCode); }
            times.Sort(); var p95 = times[^1]; output.WriteLine($"{name,-34} median {times[times.Count / 2],5} ms   worst {p95,5} ms"); return times[times.Count / 2];
        }
        var slow = new List<string>();
        foreach (var (name, url) in new[]
        {
            ("list, newest first", "/api/assets?pageSize=25"), ("list, page 40", "/api/assets?pageSize=25&page=40"), ("list, sort by name", "/api/assets?pageSize=25&sort=name"),
            ("list, search 'needle'", "/api/assets?q=needle&pageSize=25"), ("list, filter by status", "/api/assets?status=InUse&pageSize=25"), ("list, filter by category", $"/api/assets?categoryId={cat}&pageSize=25"),
            ("summary", "/api/assets/summary"), ("analytics: register", "/api/analytics/register"), ("analytics: custody", "/api/analytics/custody"), ("analytics: finance", "/api/analytics/finance"), ("analytics: overview (dashboard)", "/api/analytics/overview"), ("report: by location", "/api/reports/by-location"), ("report: warranty", "/api/reports/warranty?days=30"),
        })
            if (await Time(name, url) > 1500) slow.Add(name);
        Assert.True(slow.Count == 0, "Too slow at " + rows + " assets: " + string.Join(", ", slow));
    }
}
