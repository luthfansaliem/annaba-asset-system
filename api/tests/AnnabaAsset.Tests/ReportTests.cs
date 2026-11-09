using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Standard reports (PRD RPT-002/003).</summary>
[Collection("db")]
public sealed class ReportTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static string Prefix() => "P" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private async Task<(TestBrowser b, User u)> As(string role)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return (b, u);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<JsonElement> Report(TestBrowser b, string key, string query = "")
    {
        var res = await b.Get($"/api/reports/{key}{query}"); Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync()); return await res.Body();
    }
    private static IEnumerable<string?[]> Rows(JsonElement r) => r.GetProperty("rows").EnumerateArray().Select(row => row.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Null ? null : c.GetString()).ToArray());

    [Fact]
    public async Task Reports_are_listed_by_permission_and_cost_reports_are_closed_to_people_who_may_not_see_costs()
    {
        var (mgr, _) = await As("asset_manager"); var (cust, _) = await As("asset_custodian"); var (plain, _) = await As("user");
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get("/api/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get("/api/reports/by-holder")).StatusCode);
        Assert.Contains("maintenance-cost", (await (await mgr.Get("/api/reports")).Body()).EnumerateArray().Select(r => r.GetProperty("key").GetString()));
        var custList = (await (await cust.Get("/api/reports")).Body()).EnumerateArray().Select(r => r.GetProperty("key").GetString()).ToArray();
        Assert.DoesNotContain("maintenance-cost", custList); Assert.Contains("by-holder", custList);
        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Get("/api/reports/maintenance-cost")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Get("/api/reports/by-holder/csv")).StatusCode);                 // custodians read but don't download
        Assert.Equal(HttpStatusCode.NotFound, (await mgr.Get("/api/reports/nonsense")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Get("/api/reports/warranty?days=0")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Get("/api/reports/movements?from=2026-02-30")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Get($"/api/reports/movements?from={D(Today)}&to={D(Today.AddDays(-5))}")).StatusCode);
    }

    [Fact]
    public async Task Holder_location_warranty_movement_and_lost_reports_show_the_right_rows()
    {
        var (mgr, _) = await As("asset_manager"); var (_, holder) = await As("user");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Rpt cat", codePrefix = Prefix() }));
        var loc = await Created(await mgr.Post("/api/locations", new { code = "RPT-" + Prefix(), name = "Report room " + Prefix() }));
        var soon = await Created(await mgr.Post("/api/assets", new { name = "Soon asset", categoryId = cat, locationId = loc, warrantyUntil = D(Today.AddDays(10)) }));
        var far = await Created(await mgr.Post("/api/assets", new { name = "Far asset", categoryId = cat, warrantyUntil = D(Today.AddDays(400)) }));
        var gone = await Created(await mgr.Post("/api/assets", new { name = "Gone asset", categoryId = cat }));
        async Task<int> V(Guid id) => (await (await mgr.Get($"/api/assets/{id}")).Body()).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await mgr.Post($"/api/assets/{soon}/check-out", new { holderUserId = holder.Id, version = await V(soon) })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{gone}/status", new { to = "Lost", reason = "Left in a taxi", version = await V(gone) })).StatusCode);
        string TagOf(Guid id) => id.ToString();
        var tags = new Dictionary<Guid, string>();
        foreach (var id in new[] { soon, far, gone }) tags[id] = (await (await mgr.Get($"/api/assets/{id}")).Body()).GetProperty("tag").GetString()!;

        Assert.Contains(Rows(await Report(mgr, "by-holder")), r => r[2] == tags[soon] && r[1] == holder.Email);
        var warranty = Rows(await Report(mgr, "warranty", "?days=30")).ToList();
        Assert.Contains(warranty, r => r[0] == tags[soon] && r[4] == "10"); Assert.DoesNotContain(warranty, r => r[0] == tags[far]);
        Assert.Contains(Rows(await Report(mgr, "warranty", "?days=500")), r => r[0] == tags[far]);
        Assert.Contains(Rows(await Report(mgr, "by-location")), r => r[0]!.StartsWith("Report room") && r[2] == "1" && r[3] == "1");
        var lost = Rows(await Report(mgr, "lost")).ToList(); Assert.Contains(lost, r => r[0] == tags[gone] && r[3] == "Lost" && r[6] == "Left in a taxi"); Assert.DoesNotContain(lost, r => r[0] == tags[soon]);
        var moves = Rows(await Report(mgr, "movements", $"?from={D(Today.AddDays(-1))}&to={D(Today.AddDays(1))}")).ToList();
        Assert.Contains(moves, r => r[1] == tags[soon] && r[3] == "checked_out"); Assert.Contains(moves, r => r[1] == tags[gone] && r[3] == "status_changed" && r[5] == "Lost");
        Assert.DoesNotContain(Rows(await Report(mgr, "movements", $"?from={D(Today.AddDays(-400))}&to={D(Today.AddDays(-390))}")), r => r[1] == tags[soon]);
        Assert.NotNull(TagOf(soon));
    }

    [Fact]
    public async Task Maintenance_cost_report_totals_per_asset_and_the_csv_matches_the_screen()
    {
        var (mgr, _) = await As("asset_manager"); var (tech, tu) = await As("technician");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Cost cat", codePrefix = Prefix() }));
        var asset = await Created(await mgr.Post("/api/assets", new { name = "=Costly asset", categoryId = cat }));
        var wo = await Created(await mgr.Post("/api/work-orders", new { assetId = asset, title = "Big repair", assignedTo = tu.Id }));
        await tech.Post($"/api/work-orders/{wo}/start", new { });
        await tech.Post($"/api/work-orders/{wo}/costs", new { kind = "Parts", description = "Motor", amount = 500_000m, hours = 1m });
        await tech.Post($"/api/work-orders/{wo}/costs", new { kind = "Labor", description = "Fitting", amount = 250_000m, hours = 2.5m });

        var rows = Rows(await Report(mgr, "maintenance-cost", $"?from={D(Today.AddDays(-1))}&to={D(Today.AddDays(1))}")).ToList();
        var mine = rows.Single(r => r[1] == "=Costly asset");
        Assert.Equal("1", mine[2]); Assert.Equal(3.5m, decimal.Parse(mine[3]!, System.Globalization.CultureInfo.InvariantCulture)); Assert.Equal("IDR", mine[4]); Assert.Equal(750000m, decimal.Parse(mine[5]!, System.Globalization.CultureInfo.InvariantCulture));

        var csvRes = await mgr.Get($"/api/reports/maintenance-cost/csv?from={D(Today.AddDays(-1))}&to={D(Today.AddDays(1))}");
        Assert.Equal(HttpStatusCode.OK, csvRes.StatusCode); Assert.Equal("text/csv", csvRes.Content.Headers.ContentType!.MediaType);
        var csv = await csvRes.Content.ReadAsStringAsync();
        Assert.StartsWith("﻿tag,asset,work_orders,hours,currency,cost", csv.Split('\n')[0].TrimEnd('\r'));
        Assert.Contains("'=Costly asset", csv);                                                                                                // formula-looking text is neutralised
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(a => a.Action == "report.export" && a.TargetId == "maintenance-cost").ToListAsync()));
    }
}
