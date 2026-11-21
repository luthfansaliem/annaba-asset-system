using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

public sealed record ReportInfo(string Key, string Title, string Description, bool NeedsCost, string[] Filters);
public sealed record ReportResult(string Key, string Title, string[] Columns, List<string?[]> Rows, bool Truncated);

/// <summary>
/// PRD RPT-002/003. Standard reports built from the live data. Each one returns plain rows so the screen and the CSV are the same thing;
/// columns that show money are left out for people who may not see costs, and a report that is only about money is refused to them.
/// </summary>
public sealed class ReportService(IAppDb db, IClock clock, AuditWriter audit, AuthorizationService authz)
{
    /// <summary>What the screen shows (with a "truncated" notice). A CSV file is never cut short: it holds up to <see cref="ExportMaxRows"/> rows or it is refused, because a partial file looks complete.</summary>
    public const int MaxRows = 5000;
    public const int ExportMaxRows = 100_000;
    private int _limit = MaxRows;
    private static readonly ReportInfo[] Catalog =
    [
        new("by-holder", "Assets by holder", "Who has what right now, and since when.", false, []),
        new("by-location", "Assets by location", "How many assets are in each place.", false, []),
        new("warranty", "Warranty", "Warranties that are ending soon or have ended.", false, ["days"]),
        new("stock", "Stock on hand", "ATK, APD and other supplies per location, and which are below their reorder level.", false, []),
        new("stock-usage", "Stock handed out", "What was handed out, to whom and to which cost center.", false, ["from", "to"]),
        new("renewals", "Documents to renew", "STNK, vehicle tax, KIR, insurance and permits that are ending soon or have ended.", false, ["days"]),
        new("fuel", "Fuel by vehicle", "Fills, litres, km driven and km per litre for each vehicle; what the fuel cost for people who may see costs.", false, ["from", "to"]),
        new("movements", "Movements", "Hand-outs, returns, transfers, status changes and location corrections.", false, ["from", "to"]),
        new("lost", "Lost, stolen and written off", "Assets that left the register without being disposed of.", false, []),
        new("maintenance-cost", "Maintenance cost by asset", "What upkeep cost for each asset.", true, ["from", "to"]),
    ];

    public IReadOnlyList<ReportInfo> List(bool canCost) => Catalog.Where(r => canCost || !r.NeedsCost).ToList();

    public async Task<ReportResult> RunAsync(string key, string? days, string? from, string? to, SessionPrincipal actor, CancellationToken ct = default, bool forExport = false)
    {
        _limit = forExport ? ExportMaxRows : MaxRows;
        var info = Catalog.FirstOrDefault(r => r.Key == key) ?? throw DomainException.NotFound("Report");
        var canCost = (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsViewCost);
        if (info.NeedsCost && !canCost) throw DomainException.Denied(Permissions.AssetsViewCost);
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var f = new Dictionary<string, string>();
        var d = 30; if (!string.IsNullOrWhiteSpace(days) && (!int.TryParse(days, out d) || d is < 1 or > 3650)) f["days"] = "Use 1–3650 days.";
        var start = ParseDate(from, "from", f) ?? today.AddDays(-30); var end = ParseDate(to, "to", f) ?? today;
        if (f.Count == 0 && end < start) f["to"] = "The end can't be before the start.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        var (cols, rows) = key switch
        {
            "by-holder" => await ByHolderAsync(ct),
            "by-location" => await ByLocationAsync(ct),
            "warranty" => await WarrantyAsync(today, d, ct),
            "renewals" => await RenewalsAsync(today, d, ct),
            "stock" => await StockAsync(canCost, ct),
            "stock-usage" => await StockUsageAsync(start, end, canCost, ct),
            "fuel" => await FuelAsync(start, end, canCost, ct),
            "movements" => await MovementsAsync(start, end, ct),
            "lost" => await LostAsync(ct),
            _ => await MaintenanceCostAsync(start, end, ct),
        };
        var truncated = rows.Count > _limit;
        return new ReportResult(info.Key, info.Title, cols, truncated ? rows.Take(_limit).ToList() : rows, truncated);
    }

    public async Task<string> CsvAsync(string key, string? days, string? from, string? to, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var r = await RunAsync(key, days, from, to, actor, ct, forExport: true);
        if (r.Truncated) throw DomainException.Invariant($"This report has more than {ExportMaxRows:N0} rows, so it can't be exported complete. Narrow the dates or filters.");
        var sb = new StringBuilder(string.Join(',', r.Columns)).Append("\r\n");
        foreach (var row in r.Rows) sb.Append(string.Join(',', row.Select(AssetImportService.Csv))).Append("\r\n");
        audit.Record("report.export", "report", key, Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["rows"] = r.Rows.Count.ToString() });
        await db.SaveChangesAsync(ct);
        return sb.ToString();
    }

    // ───────── the reports ─────────
    private async Task<(string[], List<string?[]>)> ByHolderAsync(CancellationToken ct)
    {
        var rows = await db.AssetAssignments.AsNoTracking().Where(x => x.ReturnedAt == null && x.Holder != null)
            .OrderBy(x => x.Holder!.Name).ThenBy(x => x.AssignedAt).Take(_limit + 1)
            .Select(x => new { Holder = x.Holder!.Name, x.Holder.Email, Tag = db.Assets.Where(a => a.Id == x.AssetId).Select(a => a.Tag).FirstOrDefault(), Name = db.Assets.Where(a => a.Id == x.AssetId).Select(a => a.Name).FirstOrDefault(), x.AssignedAt, x.DueDate, x.ConditionOut }).ToListAsync(ct);
        return (["holder", "email", "tag", "asset", "since", "return_by", "condition"], rows.Select(r => new string?[] { r.Holder, r.Email, r.Tag, r.Name, r.AssignedAt.ToString("yyyy-MM-dd"), r.DueDate?.ToString("yyyy-MM-dd"), r.ConditionOut.ToString() }).ToList());
    }

    private async Task<(string[], List<string?[]>)> ByLocationAsync(CancellationToken ct)
    {
        var live = db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null);
        var counts = await live.GroupBy(a => a.LocationId).Select(g => new { Id = g.Key, N = g.Count(), InUse = g.Count(a => a.Status == AssetStatus.InUse), InStock = g.Count(a => a.Status == AssetStatus.InStock) }).ToListAsync(ct);
        var locs = await db.Locations.AsNoTracking().ToDictionaryAsync(l => l.Id, ct);
        string Path(Guid? id) { var parts = new List<string>(); var cur = id; var guard = 0; while (cur is { } g && locs.TryGetValue(g, out var l) && guard++ < 10) { parts.Insert(0, l.Name); cur = l.ParentId; } return parts.Count == 0 ? "(no location)" : string.Join(" › ", parts); }
        var rows = counts.Select(c => new string?[] { Path(c.Id), c.Id is { } g && locs.TryGetValue(g, out var l) ? l.Code : "", c.N.ToString(), c.InUse.ToString(), c.InStock.ToString() }).OrderBy(r => r[0]).ToList();
        return (["location", "code", "assets", "in_use", "in_stock"], rows);
    }

    private async Task<(string[], List<string?[]>)> StockAsync(bool canCost, CancellationToken ct)
    {
        var rows = await db.StockBalances.AsNoTracking().Join(db.StockItems.AsNoTracking().Where(i => i.ArchivedAt == null), b => b.ItemId, i => i.Id, (b, i) => new { b, i })
            .Where(x => x.b.Qty > 0).OrderBy(x => x.i.Group).ThenBy(x => x.i.Code).ThenBy(x => x.b.Location!.Name).Take(_limit + 1)
            .Select(x => new { x.i.Code, x.i.Name, x.i.Group, x.i.Unit, Loc = x.b.Location!.Name, x.b.Qty, x.i.MinQty, x.i.AvgCost, x.i.Currency,
                Total = db.StockBalances.Where(t => t.ItemId == x.i.Id).Sum(t => t.Qty) }).ToListAsync(ct);
        string[] cols = ["code", "item", "group", "unit", "location", "qty", "total_qty", "min_qty", "low"];
        if (canCost) cols = [.. cols, "currency", "avg_cost", "value"];
        return (cols, rows.Select(r =>
        {
            string?[] row = [r.Code, r.Name, r.Group, r.Unit, r.Loc, Num(r.Qty), Num(r.Total), Num(r.MinQty), r.Total < r.MinQty ? "yes" : "no"];
            return canCost ? [.. row, r.Currency, Num(decimal.Round(r.AvgCost, 2)), Num(decimal.Round(r.Qty * r.AvgCost, 2))] : row;
        }).ToList());
    }

    private async Task<(string[], List<string?[]>)> StockUsageAsync(DateOnly start, DateOnly end, bool canCost, CancellationToken ct)
    {
        var from = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); var to = new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var rows = await db.StockMovements.AsNoTracking().Where(m => m.Kind == StockMovementKind.Issue && m.Ts >= from && m.Ts < to).OrderBy(m => m.Ts).Take(_limit + 1)
            .Select(m => new { m.Ts, m.Item!.Code, m.Item.Name, m.Item.Group, m.Item.Unit, m.Qty, Loc = m.Location!.Name, To = m.IssuedTo != null ? m.IssuedTo.Name : null,
                Cc = m.CostCenter != null ? m.CostCenter.Code + " " + m.CostCenter.Name : null, m.Note, m.Cost, m.Currency }).ToListAsync(ct);
        string[] cols = ["when", "code", "item", "group", "qty", "unit", "location", "to", "cost_center", "note"];
        if (canCost) cols = [.. cols, "currency", "cost"];
        return (cols, rows.Select(r =>
        {
            string?[] row = [r.Ts.ToString("yyyy-MM-dd HH:mm"), r.Code, r.Name, r.Group, Num(-r.Qty), r.Unit, r.Loc, r.To, r.Cc, r.Note];
            return canCost ? [.. row, r.Currency, Num(r.Cost)] : row;
        }).ToList());
    }

    private static string Num(decimal d) => d.ToString("0.##", CultureInfo.InvariantCulture);

    private async Task<(string[], List<string?[]>)> RenewalsAsync(DateOnly today, int days, CancellationToken ct)
    {
        var until = today.AddDays(days);
        var rows = await db.AssetRenewals.AsNoTracking().Where(r => r.RemovedAt == null && r.Asset!.ArchivedAt == null && r.ExpiresOn <= until).OrderBy(r => r.ExpiresOn).ThenBy(r => r.Asset!.Tag).Take(_limit + 1)
            .Select(r => new { r.Asset!.Tag, r.Asset.Name, r.Kind, r.Title, r.Number, r.ExpiresOn, Holder = r.Asset.Holder != null ? r.Asset.Holder.Name : null, Loc = r.Asset.Location != null ? r.Asset.Location.Name : null }).ToListAsync(ct);
        return (["tag", "asset", "document", "number", "expires_on", "days_left", "holder", "location"],
            rows.Select(r => new string?[] { r.Tag, r.Name, AssetRenewalService.Label(r.Kind, r.Title), r.Number, r.ExpiresOn.ToString("yyyy-MM-dd"), (r.ExpiresOn.DayNumber - today.DayNumber).ToString(), r.Holder, r.Loc }).ToList());
    }

    /// <summary>One row per vehicle (and currency, for people who see costs). Km per litre is full-to-full over the fills in the period, like the vehicle's own log.</summary>
    private async Task<(string[], List<string?[]>)> FuelAsync(DateOnly from, DateOnly to, bool canCost, CancellationToken ct)
    {
        var fills = await db.FuelEntries.AsNoTracking().Where(f => f.VoidedAt == null && f.FilledOn >= from && f.FilledOn <= to)
            .Select(f => new { f.AssetId, f.Asset!.Tag, f.Asset.Name, f.Litres, f.Amount, f.Currency, f.OdometerKm }).ToListAsync(ct);
        string N(decimal? v) => v is { } x ? x.ToString(CultureInfo.InvariantCulture) : "";
        var rows = new List<string?[]>();
        foreach (var g in fills.GroupBy(f => new { f.AssetId, f.Tag, f.Name }).OrderBy(g => g.Key.Tag))
        {
            var (driven, kpl) = FuelService.Efficiency(g.Select(f => (f.OdometerKm, f.Litres)).ToList());
            var common = new string?[] { g.Key.Tag, g.Key.Name, g.Count().ToString(), N(g.Sum(f => f.Litres)), N(driven), N(kpl) };
            if (!canCost) { rows.Add(common); continue; }
            foreach (var c in g.GroupBy(f => f.Currency).OrderBy(c => c.Key))
            {
                var amount = c.Sum(f => f.Amount);
                rows.Add([.. common, c.Key, N(amount), driven is > 0 && g.Select(f => f.Currency).Distinct().Count() == 1 ? N(decimal.Round(amount / driven.Value, 2)) : ""]);
            }
        }
        string[] cols = canCost ? ["tag", "asset", "fills", "litres", "km_driven", "km_per_litre", "currency", "amount", "cost_per_km"] : ["tag", "asset", "fills", "litres", "km_driven", "km_per_litre"];
        return (cols, rows);
    }

    private async Task<(string[], List<string?[]>)> WarrantyAsync(DateOnly today, int days, CancellationToken ct)
    {
        var until = today.AddDays(days);
        var rows = await db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null && a.WarrantyUntil != null && a.WarrantyUntil <= until).OrderBy(a => a.WarrantyUntil).Take(_limit + 1)
            .Select(a => new { a.Tag, a.Name, Cat = a.Category!.Name, a.WarrantyUntil, Holder = a.Holder != null ? a.Holder.Name : null, Loc = a.Location != null ? a.Location.Name : null }).ToListAsync(ct);
        return (["tag", "asset", "category", "warranty_until", "days_left", "holder", "location"], rows.Select(r => new string?[] { r.Tag, r.Name, r.Cat, r.WarrantyUntil!.Value.ToString("yyyy-MM-dd"), (r.WarrantyUntil.Value.DayNumber - today.DayNumber).ToString(), r.Holder, r.Loc }).ToList());
    }

    private async Task<(string[], List<string?[]>)> MovementsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var a = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); var b = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var types = new[] { "checked_out", "checked_in", "transferred", "status_changed", "location_corrected", "disposed", "created" };
        var rows = await db.AssetEvents.AsNoTracking().Where(e => e.Ts >= a && e.Ts < b && types.Contains(e.Type)).OrderByDescending(e => e.Ts).Take(_limit + 1)
            .Select(e => new { e.Ts, Tag = db.Assets.Where(x => x.Id == e.AssetId).Select(x => x.Tag).FirstOrDefault(), Name = db.Assets.Where(x => x.Id == e.AssetId).Select(x => x.Name).FirstOrDefault(), e.Type, e.FromStatus, e.ToStatus, e.ActorLabel, e.Reason }).ToListAsync(ct);
        return (["when", "tag", "asset", "event", "from", "to", "by", "reason"], rows.Select(r => new string?[] { r.Ts.ToString("yyyy-MM-dd HH:mm"), r.Tag, r.Name, r.Type, r.FromStatus, r.ToStatus, r.ActorLabel, r.Reason }).ToList());
    }

    private async Task<(string[], List<string?[]>)> LostAsync(CancellationToken ct)
    {
        var st = new[] { AssetStatus.Lost, AssetStatus.Stolen, AssetStatus.WrittenOff };
        var rows = await db.Assets.AsNoTracking().Where(a => st.Contains(a.Status)).OrderBy(a => a.Status).ThenBy(a => a.Tag).Take(_limit + 1)
            .Select(a => new { a.Tag, a.Name, Cat = a.Category!.Name, a.Status, a.UpdatedAt, Why = db.AssetEvents.Where(e => e.AssetId == a.Id && e.ToStatus == a.Status.ToString()).OrderByDescending(e => e.Ts).Select(e => e.Reason).FirstOrDefault(), Loc = a.Location != null ? a.Location.Name : null }).ToListAsync(ct);
        return (["tag", "asset", "category", "status", "since", "last_location", "reason"], rows.Select(r => new string?[] { r.Tag, r.Name, r.Cat, r.Status.ToString(), r.UpdatedAt.ToString("yyyy-MM-dd"), r.Loc, r.Why }).ToList());
    }

    private async Task<(string[], List<string?[]>)> MaintenanceCostAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var a = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); var b = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var costs = await db.WorkOrderCosts.AsNoTracking().Where(c => c.CreatedAt >= a && c.CreatedAt < b).Select(c => new { c.WorkOrderId, c.Amount, c.Currency, c.Hours }).ToListAsync(ct);
        var woIds = costs.Select(c => c.WorkOrderId).Distinct().ToList();
        var orders = await db.WorkOrders.AsNoTracking().Where(w => woIds.Contains(w.Id)).Select(w => new { w.Id, w.AssetId, Tag = w.Asset!.Tag, Name = w.Asset.Name }).ToListAsync(ct);
        var byAsset = costs.Join(orders, c => c.WorkOrderId, o => o.Id, (c, o) => new { o.AssetId, o.Tag, o.Name, c.Currency, c.Amount, c.Hours, o.Id })
            .GroupBy(x => new { x.AssetId, x.Tag, x.Name, x.Currency }).Select(g => new string?[] { g.Key.Tag, g.Key.Name, g.Select(x => x.Id).Distinct().Count().ToString(), (g.Sum(x => x.Hours) ?? 0m).ToString(CultureInfo.InvariantCulture), g.Key.Currency, g.Sum(x => x.Amount).ToString(CultureInfo.InvariantCulture) })
            .OrderByDescending(r => decimal.Parse(r[5]!, CultureInfo.InvariantCulture)).ToList();
        return (["tag", "asset", "work_orders", "hours", "currency", "cost"], byAsset);
    }

    private static DateOnly? ParseDate(string? s, string field, Dictionary<string, string> errors)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        errors[field] = "Use YYYY-MM-DD."; return null;
    }
}
