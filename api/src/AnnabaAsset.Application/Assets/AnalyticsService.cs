using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

public sealed record Count(string Label, int Value);
public sealed record Point(string Label, decimal Value);
public sealed record Money(string Currency, decimal Value);
public sealed record Trend(string Name, List<Point> Points);

public sealed record RegisterAnalytics(int Total, int Archived, double UtilizationPercent, List<Count> ByStatus, List<Count> ByCategory, List<Count> ByLocation, List<Count> ByAge, List<Point> AddedPerMonth,
    int WarrantyExpired, int WarrantyWithin30, int WarrantyWithin90, int WithoutWarranty, List<Count> TopVendors, List<Count> TopModels,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<Money>? CostByCurrency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<Point>? CostByCategory);

public sealed record CustodyAnalytics(int HeldNow, int OverdueNow, int DueIn7Days, double? AvgHoldingDays, List<Point> HandOversPerMonth, List<Point> ReturnsPerMonth, List<Point> TransfersPerMonth,
    List<Count> ReturnCondition, List<Count> TopHolders, int RequestsPending, List<Count> RequestsByStatus, double? AvgDecisionHours, List<Point> RequestsPerMonth, int ReceiptsUnconfirmed);

public sealed record StocktakeAnalytics(int Counts, int Open, double? LatestAccuracy, double? AvgAccuracy, double? AvgDaysToClose, List<Point> AccuracyPerCount, List<Count> Differences, List<Count> Resolutions, int? OpenProgressPercent);

public sealed record MaintenanceAnalytics(int Open, int Overdue, double? AvgDaysToComplete, double PreventiveSharePercent, List<Count> ByStatus, List<Count> ByPriority, List<Point> CreatedPerMonth, List<Point> CompletedPerMonth,
    List<Count> TopAssets, int ActiveSchedules, int SchedulesDueIn30Days, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<Trend>? CostPerMonth,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<Point>? CostByKind);

public sealed record FinanceCurrencyBlock(string Currency, decimal Cost, decimal Accumulated, decimal BookValue, List<Point> DepreciationPerMonth, List<Point> BookValueTrend);
public sealed record FinanceAnalytics(int Depreciating, int NoPolicy, int BelowThreshold, List<FinanceCurrencyBlock> Currencies, List<Point> BookValueByCategory, List<Count> Disposals, List<Trend> GainLossPerMonth,
    int OpenMonths, int ClosedMonths, int Corrections, List<Money> CorrectionTotals);

/// <summary>What the dashboard shows: only the sections the signed-in person may see, plus their own assets.</summary>
public sealed record Overview(RegisterAnalytics? Register, CustodyAnalytics? Custody, StocktakeAnalytics? Stocktake, MaintenanceAnalytics? Maintenance, FinanceAnalytics? Finance, MineAnalytics Mine,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RenewalSummary? Renewals = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StockOverview? Stock = null);
/// <summary>Consumables at a glance: how many items, and how many are below their reorder level.</summary>
public sealed record StockOverview(int Items, int Low);
/// <summary><c>RenewalsDue</c>: documents of the assets I hold that have expired or are inside their reminder window.</summary>
public sealed record MineAnalytics(int Holding, int DueSoon, int Overdue, int Unconfirmed, int RequestsPending, int RenewalsDue = 0);

/// <summary>
/// Analytics for each module (register, custody, stocktake, maintenance, finance). Every figure comes straight from live data; nothing is stored.
/// Money only appears for people who may see costs, and a module's numbers only for people who may read that module.
/// </summary>
public sealed class AnalyticsService(IAppDb db, IClock clock, AuthorizationService authz)
{
    private DateTimeOffset Now => clock.UtcNow;
    private DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
    private const int Months = 12;

    private static string Key(int y, int m) => $"{y:D4}-{m:D2}";
    private List<string> MonthKeys() { var s = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-(Months - 1)); return Enumerable.Range(0, Months).Select(i => { var d = s.AddMonths(i); return Key(d.Year, d.Month); }).ToList(); }
    private DateTimeOffset WindowStart() { var s = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-(Months - 1)); return new DateTimeOffset(s.Year, s.Month, 1, 0, 0, 0, TimeSpan.Zero); }
    private List<Point> Fill(IEnumerable<(string Key, decimal Value)> rows) { var by = rows.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)); return MonthKeys().Select(k => new Point(k, by.GetValueOrDefault(k))).ToList(); }
    private static List<Count> Top(IEnumerable<Count> rows, int n, string other = "Other")
    {
        var sorted = rows.Where(r => r.Value > 0).OrderByDescending(r => r.Value).ThenBy(r => r.Label).ToList();
        if (sorted.Count <= n) return sorted;
        var head = sorted.Take(n - 1).ToList(); head.Add(new Count(other, sorted.Skip(n - 1).Sum(r => r.Value))); return head;
    }
    /// <summary>Same as <see cref="Top(IEnumerable{Count},int,string)"/> for money, which must not be squeezed into an int.</summary>
    private static List<Point> TopMoney(IEnumerable<Point> rows, int n, string other = "Other")
    {
        var sorted = rows.Where(r => r.Value > 0).OrderByDescending(r => r.Value).ThenBy(r => r.Label).ToList();
        if (sorted.Count <= n) return sorted;
        var head = sorted.Take(n - 1).ToList(); head.Add(new Point(other, sorted.Skip(n - 1).Sum(r => r.Value))); return head;
    }
    private async Task<HashSet<string>> PermsAsync(SessionPrincipal actor, CancellationToken ct) => (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).ToHashSet();

    // ───────── dashboard ─────────
    public async Task<Overview> OverviewAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var p = await PermsAsync(actor, ct);
        var reg = p.Contains(Permissions.AssetsRead) ? await RegisterAsync(actor, ct) : null;
        var cus = p.Contains(Permissions.AssetsRead) ? await CustodyAsync(ct) : null;
        var stk = p.Contains(Permissions.StocktakeRead) ? await StocktakeAsync(ct) : null;
        var mnt = p.Contains(Permissions.MaintenanceRead) ? await MaintenanceAsync(actor, ct) : null;
        var fin = p.Contains(Permissions.FinanceRead) ? await FinanceAsync(ct) : null;
        RenewalSummary? ren = null;
        if (p.Contains(Permissions.AssetsRead))
        {
            var today = Today;
            var live = db.AssetRenewals.AsNoTracking().Where(r => r.RemovedAt == null && r.Asset!.ArchivedAt == null);
            var counts = await live.GroupBy(_ => 1).Select(g => new { Expired = g.Count(r => r.ExpiresOn < today), Soon = g.Count(r => r.ExpiresOn >= today && r.ExpiresOn <= today.AddDays(r.RemindDaysBefore)), All = g.Count() }).FirstOrDefaultAsync(ct);
            ren = new RenewalSummary(counts?.Expired ?? 0, counts?.Soon ?? 0, counts?.All ?? 0);
        }
        StockOverview? stock = null;
        if (p.Contains(Permissions.AssetsRead))
        {
            var items = db.StockItems.AsNoTracking().Where(i => i.ArchivedAt == null);
            var n = await items.CountAsync(ct);
            if (n > 0) stock = new StockOverview(n, await items.CountAsync(i => (db.StockBalances.Where(b => b.ItemId == i.Id).Sum(b => (decimal?)b.Qty) ?? 0m) < i.MinQty, ct));
        }
        return new Overview(reg, cus, stk, mnt, fin, await MineAsync(actor, ct), ren, stock);
    }

    public async Task<MineAnalytics> MineAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var mine = db.AssetAssignments.AsNoTracking().Where(x => x.HolderUserId == actor.UserId && x.ReturnedAt == null);
        var today = Today;
        return new MineAnalytics(await mine.CountAsync(ct), await mine.CountAsync(x => x.DueDate != null && x.DueDate >= today && x.DueDate <= today.AddDays(7), ct), await mine.CountAsync(x => x.DueDate != null && x.DueDate < today, ct),
            await mine.CountAsync(x => x.AcknowledgedAt == null && x.ReceiptNo != null, ct), await db.AssetRequests.AsNoTracking().CountAsync(r => r.RequesterId == actor.UserId && r.Status == AssetRequestStatus.Pending, ct),
            await db.AssetRenewals.AsNoTracking().CountAsync(r => r.RemovedAt == null && r.Asset!.HolderUserId == actor.UserId && r.Asset.ArchivedAt == null && r.ExpiresOn <= today.AddDays(r.RemindDaysBefore), ct));
    }

    // ───────── register ─────────
    public async Task<RegisterAnalytics> RegisterAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var canCost = (await PermsAsync(actor, ct)).Contains(Permissions.AssetsViewCost);
        var live = db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null);
        var total = await live.CountAsync(ct); var archived = await db.Assets.AsNoTracking().CountAsync(a => a.ArchivedAt != null, ct);

        var status = await live.GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var inUse = status.Where(s => s.Key == AssetStatus.InUse).Sum(s => s.N);
        var usable = status.Where(s => s.Key is AssetStatus.InUse or AssetStatus.InStock or AssetStatus.InMaintenance).Sum(s => s.N);

        var cats = await db.AssetCategories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var byCat = await live.GroupBy(a => a.CategoryId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var locs = await db.Locations.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var byLoc = await live.GroupBy(a => a.LocationId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);

        var today = Today;
        var y1 = today.AddYears(-1); var y3 = today.AddYears(-3); var y5 = today.AddYears(-5);
        var age = new List<Count>
        {
            new("Under 1 year", await live.CountAsync(a => a.AcquisitionDate != null && a.AcquisitionDate > y1, ct)),
            new("1–3 years", await live.CountAsync(a => a.AcquisitionDate != null && a.AcquisitionDate <= y1 && a.AcquisitionDate > y3, ct)),
            new("3–5 years", await live.CountAsync(a => a.AcquisitionDate != null && a.AcquisitionDate <= y3 && a.AcquisitionDate > y5, ct)),
            new("Over 5 years", await live.CountAsync(a => a.AcquisitionDate != null && a.AcquisitionDate <= y5, ct)),
            new("Date not recorded", await live.CountAsync(a => a.AcquisitionDate == null, ct)),
        };

        var from = WindowStart();
        var added = await live.Where(a => a.CreatedAt >= from).GroupBy(a => new { a.CreatedAt.Year, a.CreatedAt.Month }).Select(g => new { g.Key.Year, g.Key.Month, N = g.Count() }).ToListAsync(ct);

        var vendors = await db.Vendors.AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var byVendor = await live.Where(a => a.VendorId != null).GroupBy(a => a.VendorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var models = await db.AssetModels.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.Brand + " " + m.Name, ct);
        var byModel = await live.Where(a => a.ModelId != null).GroupBy(a => a.ModelId!.Value).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);

        List<Money>? cost = null; List<Point>? costByCat = null;
        if (canCost)
        {
            cost = (await live.Where(a => a.AcquisitionCost != null).GroupBy(a => a.Currency).Select(g => new { g.Key, Sum = g.Sum(a => a.AcquisitionCost!.Value) }).ToListAsync(ct)).Select(x => new Money(x.Key, x.Sum)).OrderBy(x => x.Currency).ToList();
            var main = cost.OrderByDescending(c => c.Value).FirstOrDefault()?.Currency;
            if (main is not null)
            {
                var rows = await live.Where(a => a.AcquisitionCost != null && a.Currency == main).GroupBy(a => a.CategoryId).Select(g => new { g.Key, Sum = g.Sum(a => a.AcquisitionCost!.Value) }).ToListAsync(ct);
                costByCat = TopMoney(rows.Select(r => new Point($"{cats.GetValueOrDefault(r.Key, "—")} ({main})", Math.Round(r.Sum))), 8);
            }
        }

        var d30 = today.AddDays(30); var d90 = today.AddDays(90);
        return new RegisterAnalytics(total, archived, usable == 0 ? 0 : Math.Round(100.0 * inUse / usable, 1),
            status.Select(s => new Count(s.Key.ToString(), s.N)).OrderByDescending(c => c.Value).ToList(),
            Top(byCat.Select(c => new Count(cats.GetValueOrDefault(c.Key, "—"), c.N)), 8),
            Top(byLoc.Select(l => new Count(l.Key is { } k ? locs.GetValueOrDefault(k, "—") : "No location", l.N)), 8),
            age,
            Fill(added.Select(a => (Key(a.Year, a.Month), (decimal)a.N))),
            await live.CountAsync(a => a.WarrantyUntil != null && a.WarrantyUntil < today, ct),
            await live.CountAsync(a => a.WarrantyUntil != null && a.WarrantyUntil >= today && a.WarrantyUntil <= d30, ct),
            await live.CountAsync(a => a.WarrantyUntil != null && a.WarrantyUntil >= today && a.WarrantyUntil <= d90, ct),
            await live.CountAsync(a => a.WarrantyUntil == null, ct),
            Top(byVendor.Select(v => new Count(vendors.GetValueOrDefault(v.Key, "—"), v.N)), 5),
            Top(byModel.Select(m => new Count(models.GetValueOrDefault(m.Key, "—"), m.N)), 5), cost, costByCat);
    }

    // ───────── custody ─────────
    public async Task<CustodyAnalytics> CustodyAsync(CancellationToken ct = default)
    {
        var today = Today; var from = WindowStart();
        var open = db.AssetAssignments.AsNoTracking().Where(x => x.ReturnedAt == null);
        var held = await open.CountAsync(ct);
        var overdue = await open.CountAsync(x => x.DueDate != null && x.DueDate < today, ct);
        var due7 = await open.CountAsync(x => x.DueDate != null && x.DueDate >= today && x.DueDate <= today.AddDays(7), ct);
        var unconfirmed = await open.CountAsync(x => x.AcknowledgedAt == null && x.ReceiptNo != null, ct);

        var closed = await db.AssetAssignments.AsNoTracking().Where(x => x.ReturnedAt != null && x.ReturnedAt >= from).Select(x => new { x.AssignedAt, Returned = x.ReturnedAt!.Value, x.ConditionIn }).ToListAsync(ct);
        double? avg = closed.Count == 0 ? null : Math.Round(closed.Average(x => (x.Returned - x.AssignedAt).TotalDays), 1);
        var handovers = await db.AssetAssignments.AsNoTracking().Where(x => x.AssignedAt >= from).GroupBy(x => new { x.AssignedAt.Year, x.AssignedAt.Month }).Select(g => new { g.Key.Year, g.Key.Month, N = g.Count() }).ToListAsync(ct);
        var transfers = await db.AssetAssignments.AsNoTracking().Where(x => x.AssignedAt >= from && x.TransferredFromUserId != null).GroupBy(x => new { x.AssignedAt.Year, x.AssignedAt.Month }).Select(g => new { g.Key.Year, g.Key.Month, N = g.Count() }).ToListAsync(ct);
        var cond = closed.Where(x => x.ConditionIn != null).GroupBy(x => x.ConditionIn!.Value.ToString()).Select(g => new Count(g.Key, g.Count())).OrderByDescending(c => c.Value).ToList();

        var holders = await open.GroupBy(x => x.HolderUserId).Select(g => new { g.Key, N = g.Count() }).OrderByDescending(g => g.N).Take(5).ToListAsync(ct);
        var ids = holders.Select(h => h.Key).ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var reqs = db.AssetRequests.AsNoTracking();
        var byStatus = await reqs.GroupBy(r => r.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var decided = await reqs.Where(r => r.DecidedAt != null && r.CreatedAt >= from).Select(r => new { r.CreatedAt, Decided = r.DecidedAt!.Value }).ToListAsync(ct);
        var perMonth = await reqs.Where(r => r.CreatedAt >= from).GroupBy(r => new { r.CreatedAt.Year, r.CreatedAt.Month }).Select(g => new { g.Key.Year, g.Key.Month, N = g.Count() }).ToListAsync(ct);

        // returns per month come from the rows we already loaded
        var returns = closed.GroupBy(x => Key(x.Returned.UtcDateTime.Year, x.Returned.UtcDateTime.Month)).Select(g => (g.Key, (decimal)g.Count()));
        return new CustodyAnalytics(held, overdue, due7, avg, Fill(handovers.Select(h => (Key(h.Year, h.Month), (decimal)h.N))), Fill(returns), Fill(transfers.Select(h => (Key(h.Year, h.Month), (decimal)h.N))), cond,
            holders.Select(h => new Count(names.GetValueOrDefault(h.Key, "—"), h.N)).ToList(), byStatus.Where(s => s.Key == AssetRequestStatus.Pending).Sum(s => s.N),
            byStatus.Select(s => new Count(s.Key.ToString(), s.N)).OrderByDescending(c => c.Value).ToList(), decided.Count == 0 ? null : Math.Round(decided.Average(x => (x.Decided - x.CreatedAt).TotalHours), 1),
            Fill(perMonth.Select(h => (Key(h.Year, h.Month), (decimal)h.N))), unconfirmed);
    }

    // ───────── stocktake ─────────
    public async Task<StocktakeAnalytics> StocktakeAsync(CancellationToken ct = default)
    {
        var all = db.Stocktakes.AsNoTracking();
        var open = await all.CountAsync(s => s.Status == StocktakeStatus.Open, ct);
        var closedCounts = await all.Where(s => s.Status == StocktakeStatus.Closed).OrderByDescending(s => s.StartedAt).Take(12).Select(s => new { s.Id, s.Name, s.StartedAt, s.ClosedAt }).ToListAsync(ct);
        var ids = closedCounts.Select(c => c.Id).ToList();
        var items = await db.StocktakeItems.AsNoTracking().Where(i => ids.Contains(i.StocktakeId)).GroupBy(i => new { i.StocktakeId, i.Result, i.IsUnexpected }).Select(g => new { g.Key.StocktakeId, g.Key.Result, g.Key.IsUnexpected, N = g.Count() }).ToListAsync(ct);
        var res = await db.StocktakeItems.AsNoTracking().Where(i => ids.Contains(i.StocktakeId) && i.Resolution != StocktakeResolution.None).GroupBy(i => i.Resolution).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);

        var acc = new List<(string Name, double Pct)>();
        foreach (var c in closedCounts.OrderBy(c => c.StartedAt))
        {
            var rows = items.Where(i => i.StocktakeId == c.Id && !i.IsUnexpected).ToList(); var expected = rows.Sum(r => r.N);
            var found = rows.Where(r => r.Result is StocktakeResult.Found or StocktakeResult.FoundElsewhere or StocktakeResult.Damaged).Sum(r => r.N);
            if (expected > 0) acc.Add((c.Name, Math.Round(100.0 * found / expected, 1)));
        }
        var diffs = new List<Count>
        {
            new("Missing", items.Where(i => i.Result == StocktakeResult.Missing && !i.IsUnexpected).Sum(i => i.N)),
            new("Found elsewhere", items.Where(i => i.Result == StocktakeResult.FoundElsewhere).Sum(i => i.N)),
            new("Damaged", items.Where(i => i.Result == StocktakeResult.Damaged).Sum(i => i.N)),
            new("Not on the list", items.Where(i => i.IsUnexpected).Sum(i => i.N)),
        };
        int? progress = null;
        var openCount = await all.Where(s => s.Status == StocktakeStatus.Open).Select(s => s.Id).FirstOrDefaultAsync(ct);
        if (openCount != Guid.Empty)
        {
            var o = await db.StocktakeItems.AsNoTracking().Where(i => i.StocktakeId == openCount && !i.IsUnexpected).GroupBy(i => i.Result == StocktakeResult.Pending).Select(g => new { Pending = g.Key, N = g.Count() }).ToListAsync(ct);
            var totalItems = o.Sum(x => x.N); progress = totalItems == 0 ? 0 : (int)Math.Round(100.0 * o.Where(x => !x.Pending).Sum(x => x.N) / totalItems);
        }
        var closeDays = closedCounts.Where(c => c.ClosedAt != null).Select(c => (c.ClosedAt!.Value - c.StartedAt).TotalDays).ToList();
        return new StocktakeAnalytics(closedCounts.Count + open, open, acc.Count == 0 ? null : acc[^1].Pct, acc.Count == 0 ? null : Math.Round(acc.Average(a => a.Pct), 1), closeDays.Count == 0 ? null : Math.Round(closeDays.Average(), 1),
            acc.Select(a => new Point(a.Name, (decimal)a.Pct)).ToList(), diffs, res.Select(r => new Count(r.Key.ToString(), r.N)).OrderByDescending(c => c.Value).ToList(), progress);
    }

    // ───────── maintenance ─────────
    public async Task<MaintenanceAnalytics> MaintenanceAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var canCost = (await PermsAsync(actor, ct)).Contains(Permissions.AssetsViewCost);
        var today = Today; var from = WindowStart();
        var wo = db.WorkOrders.AsNoTracking();
        var live = new[] { WorkOrderStatus.Open, WorkOrderStatus.Assigned, WorkOrderStatus.InProgress };
        var byStatus = await wo.GroupBy(w => w.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var openN = byStatus.Where(s => live.Contains(s.Key)).Sum(s => s.N);
        var overdue = await wo.CountAsync(w => live.Contains(w.Status) && w.DueDate != null && w.DueDate < today, ct);
        var prio = await wo.Where(w => live.Contains(w.Status)).GroupBy(w => w.Priority).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var done = await wo.Where(w => w.CompletedAt != null && w.CompletedAt >= from).Select(w => new { w.CreatedAt, Done = w.CompletedAt!.Value }).ToListAsync(ct);
        var created = await wo.Where(w => w.CreatedAt >= from).GroupBy(w => new { w.CreatedAt.Year, w.CreatedAt.Month }).Select(g => new { g.Key.Year, g.Key.Month, N = g.Count() }).ToListAsync(ct);
        var kinds = await wo.Where(w => w.CreatedAt >= from).GroupBy(w => w.Kind).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var kindTotal = kinds.Sum(k => k.N); var prev = kinds.Where(k => k.Key == WorkOrderKind.Preventive).Sum(k => k.N);
        var tops = await wo.Where(w => w.CreatedAt >= from).GroupBy(w => w.AssetId).Select(g => new { g.Key, N = g.Count() }).OrderByDescending(g => g.N).Take(5).ToListAsync(ct);
        var ids = tops.Select(t => t.Key).ToList();
        var assets = await db.Assets.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Tag + " " + a.Name, ct);
        var sched = db.MaintenanceSchedules.AsNoTracking().Where(s => s.Active);

        List<Trend>? costTrend = null; List<Point>? costKind = null;
        if (canCost)
        {
            var costs = await db.WorkOrderCosts.AsNoTracking().Where(c => c.CreatedAt >= from).Select(c => new { c.CreatedAt, c.Amount, c.Currency, c.Kind }).ToListAsync(ct);
            costTrend = costs.GroupBy(c => c.Currency).Select(g => new Trend(g.Key, Fill(g.Select(c => (Key(c.CreatedAt.UtcDateTime.Year, c.CreatedAt.UtcDateTime.Month), c.Amount))))).OrderBy(t => t.Name).ToList();
            var main = costs.GroupBy(c => c.Currency).OrderByDescending(g => g.Sum(c => c.Amount)).FirstOrDefault()?.Key;
            costKind = main is null ? [] : costs.Where(c => c.Currency == main).GroupBy(c => c.Kind).Select(g => new Point($"{g.Key} ({main})", Math.Round(g.Sum(c => c.Amount)))).OrderByDescending(c => c.Value).ToList();
        }
        return new MaintenanceAnalytics(openN, overdue, done.Count == 0 ? null : Math.Round(done.Average(d => (d.Done - d.CreatedAt).TotalDays), 1), kindTotal == 0 ? 0 : Math.Round(100.0 * prev / kindTotal, 1),
            byStatus.Select(s => new Count(s.Key.ToString(), s.N)).OrderByDescending(c => c.Value).ToList(), prio.Select(s => new Count(s.Key.ToString(), s.N)).OrderByDescending(c => c.Value).ToList(),
            Fill(created.Select(c => (Key(c.Year, c.Month), (decimal)c.N))), Fill(done.GroupBy(d => Key(d.Done.UtcDateTime.Year, d.Done.UtcDateTime.Month)).Select(g => (g.Key, (decimal)g.Count()))),
            tops.Select(t => new Count(assets.GetValueOrDefault(t.Key, "—"), t.N)).ToList(), await sched.CountAsync(ct), await sched.CountAsync(s => s.NextDueDate <= today.AddDays(30), ct), costTrend, costKind);
    }

    // ───────── finance ─────────
    public async Task<FinanceAnalytics> FinanceAsync(CancellationToken ct = default)
    {
        var from = WindowStart(); var fromDate = DateOnly.FromDateTime(from.UtcDateTime);
        var threshold = await db.FinanceSettings.AsNoTracking().Select(f => f.CapitalizationThreshold).FirstOrDefaultAsync(ct);
        var live = db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null && a.Status != AssetStatus.Disposed && a.Status != AssetStatus.WrittenOff);
        var depreciating = await live.CountAsync(a => a.DepreciationMethod != DepreciationMethod.None, ct);
        var below = await live.CountAsync(a => a.AcquisitionCost != null && a.AcquisitionCost < threshold, ct);
        var noPolicy = await live.CountAsync(a => a.DepreciationMethod == DepreciationMethod.None && a.AcquisitionCost != null && a.AcquisitionCost >= threshold, ct);

        var costs = await live.Where(a => a.AcquisitionCost != null).GroupBy(a => a.Currency).Select(g => new { Cur = g.Key, Sum = g.Sum(a => a.AcquisitionCost!.Value) }).ToListAsync(ct);
        var liveIds = live.Select(a => a.Id);
        var accs = await db.DepreciationEntries.AsNoTracking().Where(e => liveIds.Contains(e.AssetId)).GroupBy(e => e.Currency).Select(g => new { Cur = g.Key, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        var adjs = await db.DepreciationAdjustments.AsNoTracking().Where(e => liveIds.Contains(e.AssetId)).GroupBy(e => e.Currency).Select(g => new { Cur = g.Key, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        var monthly = await db.DepreciationEntries.AsNoTracking().Where(e => e.Period >= fromDate).GroupBy(e => new { e.Currency, e.Period }).Select(g => new { g.Key.Currency, g.Key.Period, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        var monthlyAdj = await db.DepreciationAdjustments.AsNoTracking().Where(e => e.Period >= fromDate).GroupBy(e => new { e.Currency, e.Period }).Select(g => new { g.Key.Currency, g.Key.Period, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        // the walk back from today's book value must use only the assets that value is made of
        var monthlyLive = await db.DepreciationEntries.AsNoTracking().Where(e => e.Period >= fromDate && liveIds.Contains(e.AssetId)).GroupBy(e => new { e.Currency, e.Period }).Select(g => new { g.Key.Currency, g.Key.Period, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        var monthlyAdjLive = await db.DepreciationAdjustments.AsNoTracking().Where(e => e.Period >= fromDate && liveIds.Contains(e.AssetId)).GroupBy(e => new { e.Currency, e.Period }).Select(g => new { g.Key.Currency, g.Key.Period, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);

        var blocks = new List<FinanceCurrencyBlock>();
        foreach (var c in costs.OrderBy(c => c.Cur))
        {
            var acc = accs.FirstOrDefault(x => x.Cur == c.Cur)?.Sum ?? 0m; acc += adjs.FirstOrDefault(x => x.Cur == c.Cur)?.Sum ?? 0m;
            var dep = Fill(monthly.Where(m => m.Currency == c.Cur).Select(m => (Key(m.Period.Year, m.Period.Month), m.Sum)).Concat(monthlyAdj.Where(m => m.Currency == c.Cur).Select(m => (Key(m.Period.Year, m.Period.Month), m.Sum))));
            // book value over the last 12 months, walked backwards from today
            var liveSeries = Fill(monthlyLive.Where(m => m.Currency == c.Cur).Select(m => (Key(m.Period.Year, m.Period.Month), m.Sum)).Concat(monthlyAdjLive.Where(m => m.Currency == c.Cur).Select(m => (Key(m.Period.Year, m.Period.Month), m.Sum))));
            var bv = new List<Point>(); var running = c.Sum - acc; var rev = new List<Point>();
            for (var i = liveSeries.Count - 1; i >= 0; i--) { rev.Add(new Point(liveSeries[i].Label, running)); running += liveSeries[i].Value; }
            rev.Reverse(); bv.AddRange(rev);
            blocks.Add(new FinanceCurrencyBlock(c.Cur, c.Sum, acc, c.Sum - acc, dep, bv));
        }

        // book value by category for the largest currency
        List<Point> bvCat = [];
        var main = blocks.OrderByDescending(b => b.Cost).FirstOrDefault()?.Currency;
        if (main is not null)
        {
            var assets = await live.Where(a => a.AcquisitionCost != null && a.Currency == main).Select(a => new { a.Id, a.CategoryId, Cost = a.AcquisitionCost!.Value }).Take(50_000).ToListAsync(ct);
            var perAsset = await db.DepreciationEntries.AsNoTracking().Where(e => e.Currency == main && liveIds.Contains(e.AssetId)).GroupBy(e => e.AssetId).Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
            var perAssetAdj = await db.DepreciationAdjustments.AsNoTracking().Where(e => e.Currency == main && liveIds.Contains(e.AssetId)).GroupBy(e => e.AssetId).Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
            var cats = await db.AssetCategories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            var rows = assets.GroupBy(a => a.CategoryId).Select(g => new Point($"{cats.GetValueOrDefault(g.Key, "—")} ({main})", Math.Round(g.Sum(a => a.Cost - perAsset.GetValueOrDefault(a.Id) - perAssetAdj.GetValueOrDefault(a.Id)))));
            bvCat = TopMoney(rows, 8);
        }

        var disp = await db.Disposals.AsNoTracking().GroupBy(d => d.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var approved = await db.Disposals.AsNoTracking().Where(d => d.Status == DisposalStatus.Approved && d.DisposalDate >= fromDate && d.GainLoss != null).Select(d => new { d.DisposalDate, d.Currency, GainLoss = d.GainLoss!.Value }).ToListAsync(ct);
        var gl = approved.GroupBy(a => a.Currency).Select(g => new Trend(g.Key, Fill(g.Select(a => (Key(a.DisposalDate.Year, a.DisposalDate.Month), a.GainLoss))))).OrderBy(t => t.Name).ToList();
        var closedMonths = await db.FiscalPeriods.AsNoTracking().CountAsync(p => p.Status == PeriodStatus.Closed, ct);
        var withFigures = await db.DepreciationEntries.AsNoTracking().Select(e => e.Period).Distinct().CountAsync(ct);
        var corr = await db.DepreciationAdjustments.AsNoTracking().GroupBy(e => e.Currency).Select(g => new { g.Key, N = g.Count(), Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        return new FinanceAnalytics(depreciating, noPolicy, below, blocks, bvCat, disp.Select(d => new Count(d.Key.ToString(), d.N)).OrderByDescending(c => c.Value).ToList(), gl, Math.Max(0, withFigures - closedMonths), closedMonths,
            corr.Sum(c => c.N), corr.Select(c => new Money(c.Key, c.Sum)).OrderBy(c => c.Currency).ToList());
    }
}
