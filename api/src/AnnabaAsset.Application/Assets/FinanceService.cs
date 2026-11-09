using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Application.Users;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

public sealed record FinanceSettingsDto(decimal CapitalizationThreshold, string DefaultMethod);
public sealed record SaveFinanceSettings(decimal? CapitalizationThreshold, string? DefaultMethod);
public sealed record SavePolicy(string? Method, int? UsefulLifeMonths, decimal? ResidualValue, DateOnly? Start);
public sealed record AssetFinanceDto(Guid AssetId, string Tag, string Name, string Status, decimal? Cost, string Currency, string Method, int? UsefulLifeMonths, decimal ResidualValue, DateOnly? Start,
    bool Eligible, string? Reason, decimal Accumulated, decimal? BookValue, int Entries, decimal? NextAmount, DateOnly? NextPeriod, bool PolicyLocked);
public sealed record RunRequest(DateOnly? Period);
public sealed record RunResult(DateOnly Period, int Created, int Assets, int SkippedClosed);
public sealed record EntryRow(Guid Id, Guid AssetId, string Tag, string Name, DateOnly Period, decimal Amount, decimal AccumulatedAfter, decimal BookValueAfter, string Method, string Currency);
public sealed record EntryPage(IReadOnlyList<EntryRow> Data, int Page, int PageSize, int Total, decimal TotalAmount, string PeriodStatus, DateOnly Period);
public sealed record PeriodRow(DateOnly Period, string Status, int Entries, decimal Amount);
public sealed record RequestDisposal(string? Kind, DateOnly? Date, decimal? Proceeds, string? Note);
public sealed record DecideDisposal(string? Note);
public sealed record DisposalRow(Guid Id, Guid AssetId, string Tag, string Name, string Kind, DateOnly Date, decimal Proceeds, string Currency, string? Note, string Status, string? RequestedByName, DateTimeOffset RequestedAt,
    string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote, decimal? BookValue, decimal? GainLoss);
public sealed record FinanceSummary(int Depreciating, int BelowThreshold, int NoPolicy, List<CurrencyTotal> Totals);
public sealed record CurrencyTotal(string Currency, decimal Cost, decimal Accumulated, decimal BookValue);

/// <summary>
/// PRD FIN-001…006. Depreciation policy per asset, a monthly run that is safe to repeat, periods that lock once closed, and disposals that need a second person.
/// Nothing here posts to an accounting system: the figures are exported (FIN-006).
/// </summary>
public sealed class FinanceService(IAppDb db, IClock clock, AuditWriter audit, AssetNotifier notify)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    // ───────── settings ─────────
    public async Task<FinanceSettingsDto> SettingsAsync(CancellationToken ct = default)
    {
        var s = await db.FinanceSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        return new FinanceSettingsDto(s?.CapitalizationThreshold ?? 0, (s?.DefaultMethod ?? DepreciationMethod.StraightLine).ToString());
    }

    public async Task<FinanceSettingsDto> SaveSettingsAsync(SaveFinanceSettings req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        if (req.CapitalizationThreshold is null or < 0 or > 9_999_999_999_999m) f["capitalizationThreshold"] = "Enter an amount of zero or more.";
        if (!Enum.TryParse<DepreciationMethod>(req.DefaultMethod, true, out var method) || method == DepreciationMethod.None) f["defaultMethod"] = "Use StraightLine or DecliningBalance.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var s = await db.FinanceSettings.FirstOrDefaultAsync(ct);
        var before = s?.CapitalizationThreshold;
        if (s is null) { s = new FinanceSettings(); db.FinanceSettings.Add(s); }
        s.CapitalizationThreshold = req.CapitalizationThreshold!.Value; s.DefaultMethod = method; s.UpdatedAt = clock.UtcNow; s.UpdatedBy = actor.UserId;
        audit.Record("finance.settings", "finance", null, Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["method"] = method.ToString() },
            [new AuditDiff("capitalizationThreshold", (before ?? 0).ToString(CultureInfo.InvariantCulture), s.CapitalizationThreshold.ToString(CultureInfo.InvariantCulture))]);
        await db.SaveChangesAsync(ct);
        return await SettingsAsync(ct);
    }

    // ───────── per asset ─────────
    public async Task<AssetFinanceDto> AssetAsync(Guid assetId, CancellationToken ct = default)
    {
        var a = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        var threshold = (await SettingsAsync(ct)).CapitalizationThreshold;
        var entries = await db.DepreciationEntries.AsNoTracking().Where(e => e.AssetId == assetId).OrderBy(e => e.Period).Select(e => new { e.Period, e.Amount, e.AccumulatedAfter }).ToListAsync(ct);
        var accumulated = entries.LastOrDefault()?.AccumulatedAfter ?? 0m;
        var (eligible, reason) = Eligibility(a, threshold);
        decimal? nextAmount = null; DateOnly? nextPeriod = null;
        if (eligible && a.AcquisitionCost is { } cost && a.DepreciationStart is { } st && a.UsefulLifeMonths is { } life)
        {
            var sched = DepreciationCalculator.Schedule(cost, a.ResidualValue, life, a.DepreciationMethod);
            if (entries.Count < sched.Count) { nextAmount = sched[entries.Count]; nextPeriod = DepreciationCalculator.PeriodOf(st).AddMonths(entries.Count); }
        }
        return new AssetFinanceDto(a.Id, a.Tag, a.Name, a.Status.ToString(), a.AcquisitionCost, a.Currency, a.DepreciationMethod.ToString(), a.UsefulLifeMonths, a.ResidualValue, a.DepreciationStart, eligible, reason, accumulated,
            a.AcquisitionCost is { } c ? c - accumulated : null, entries.Count, nextAmount, nextPeriod, entries.Count > 0 || a.Status is AssetStatus.Disposed or AssetStatus.WrittenOff);
    }

    public async Task<AssetFinanceDto> SetPolicyAsync(Guid assetId, SavePolicy req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null || a.Status is AssetStatus.Disposed or AssetStatus.WrittenOff) throw DomainException.Invariant("This asset is out of the books; its policy can't change.");
        if (await db.DepreciationEntries.AnyAsync(e => e.AssetId == assetId, ct)) throw DomainException.Conflict("Depreciation has already started for this asset. The policy is locked so past figures stay true.");
        var f = new Dictionary<string, string>();
        if (!Enum.TryParse<DepreciationMethod>(req.Method, true, out var method)) f["method"] = "Use None, StraightLine or DecliningBalance.";
        if (method != DepreciationMethod.None)
        {
            if (a.AcquisitionCost is null or <= 0) f["method"] = "Record what the asset cost before depreciating it.";
            if (req.UsefulLifeMonths is null or < 1 or > 1200) f["usefulLifeMonths"] = "Use 1–1200 months.";
            if (req.Start is null) f["start"] = "Choose the month it was put into use.";
            if (req.ResidualValue is null or < 0 || (a.AcquisitionCost is { } c && req.ResidualValue > c)) f["residualValue"] = "Use zero up to the cost.";
            var threshold = (await SettingsAsync(ct)).CapitalizationThreshold;
            if (a.AcquisitionCost is { } cost && cost < threshold) f["method"] = "The cost is below the capitalization threshold, so this asset isn't depreciated.";
        }
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var diff = new List<AuditDiff> { new("method", a.DepreciationMethod.ToString(), method.ToString()), new("usefulLifeMonths", a.UsefulLifeMonths?.ToString() ?? "", req.UsefulLifeMonths?.ToString() ?? ""),
            new("start", a.DepreciationStart?.ToString("yyyy-MM-dd") ?? "", req.Start?.ToString("yyyy-MM-dd") ?? "") };
        a.DepreciationMethod = method; a.UsefulLifeMonths = method == DepreciationMethod.None ? null : req.UsefulLifeMonths; a.ResidualValue = method == DepreciationMethod.None ? 0 : req.ResidualValue ?? 0;
        a.DepreciationStart = method == DepreciationMethod.None ? null : DepreciationCalculator.PeriodOf(req.Start!.Value); a.Version++; a.UpdatedAt = clock.UtcNow; a.UpdatedBy = actor.UserId;
        audit.Record("asset.finance_policy", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag }, diff); // amounts stay out of the audit diff
        await db.SaveChangesAsync(ct);
        return await AssetAsync(assetId, ct);
    }

    private static (bool Eligible, string? Reason) Eligibility(Asset a, decimal threshold)
    {
        if (a.ArchivedAt is not null) return (false, "Archived");
        if (a.Status is AssetStatus.Disposed or AssetStatus.WrittenOff) return (false, "Out of the books");
        if (a.DepreciationMethod == DepreciationMethod.None) return (false, "No depreciation policy");
        if (a.AcquisitionCost is null or <= 0) return (false, "No cost recorded");
        if (a.AcquisitionCost < threshold) return (false, "Below the capitalization threshold");
        if (a.DepreciationStart is null || a.UsefulLifeMonths is null) return (false, "Policy incomplete");
        return (true, null);
    }

    // ───────── the monthly run ─────────
    /// <summary>Writes the depreciation for <paramref name="period"/> (and any earlier months an asset is missing). Repeating it changes nothing; a closed month is never touched.</summary>
    public async Task<RunResult> RunAsync(RunRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var period = DepreciationCalculator.PeriodOf(req.Period ?? Today);
        if (period > DepreciationCalculator.PeriodOf(Today)) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["period"] = "A future month can't be run yet." });
        if (await db.FiscalPeriods.AnyAsync(p => p.Period == period && p.Status == PeriodStatus.Closed, ct)) throw DomainException.Conflict("That month is closed.");
        var threshold = (await SettingsAsync(ct)).CapitalizationThreshold;
        var closed = (await db.FiscalPeriods.AsNoTracking().Where(p => p.Status == PeriodStatus.Closed).Select(p => p.Period).ToListAsync(ct)).ToHashSet();
        var assets = await db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null && a.DepreciationMethod != DepreciationMethod.None && a.AcquisitionCost != null && a.DepreciationStart != null && a.DepreciationStart <= period
            && a.Status != AssetStatus.Disposed && a.Status != AssetStatus.WrittenOff).ToListAsync(ct);
        var ids = assets.Select(a => a.Id).ToList();
        var existing = (await db.DepreciationEntries.AsNoTracking().Where(e => ids.Contains(e.AssetId)).Select(e => new { e.AssetId, e.Period }).ToListAsync(ct)).Select(e => (e.AssetId, e.Period)).ToHashSet();
        var created = 0; var touched = 0; var skipped = 0;
        await db.InTransactionAsync(async () =>
        {
            foreach (var a in assets)
            {
                if (Eligibility(a, threshold).Eligible is false) continue;
                var sched = DepreciationCalculator.Schedule(a.AcquisitionCost!.Value, a.ResidualValue, a.UsefulLifeMonths!.Value, a.DepreciationMethod);
                var start = DepreciationCalculator.PeriodOf(a.DepreciationStart!.Value); var last = Math.Min(DepreciationCalculator.MonthsBetween(start, period), sched.Count - 1);
                var acc = 0m; var any = false;
                for (var k = 0; k <= last; k++)
                {
                    var p = start.AddMonths(k); acc += sched[k];
                    if (existing.Contains((a.Id, p))) continue;
                    if (closed.Contains(p)) { skipped++; continue; }
                    db.DepreciationEntries.Add(new DepreciationEntry { AssetId = a.Id, Period = p, Amount = sched[k], AccumulatedAfter = acc, BookValueAfter = a.AcquisitionCost.Value - acc, Method = a.DepreciationMethod, Currency = a.Currency, CreatedAt = clock.UtcNow, CreatedBy = actor.UserId });
                    created++; any = true;
                }
                if (any) touched++;
            }
            audit.Record("finance.depreciation_run", "finance", period.ToString("yyyy-MM"), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["period"] = period.ToString("yyyy-MM"), ["entries"] = created.ToString() });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { throw DomainException.Conflict("Another run just wrote the same months. Check the result and run again if needed."); }
            return 0;
        }, ct);
        return new RunResult(period, created, touched, skipped);
    }

    public async Task<EntryPage> EntriesAsync(DateOnly? period, string? q, int page, int pageSize, CancellationToken ct = default)
    {
        var p = DepreciationCalculator.PeriodOf(period ?? Today); page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.DepreciationEntries.AsNoTracking().Where(e => e.Period == p);
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim().ToLowerInvariant(); query = query.Where(e => e.Asset!.Tag.ToLower().Contains(t) || e.Asset.Name.ToLower().Contains(t)); }
        var total = await query.CountAsync(ct); var sum = total == 0 ? 0m : await query.SumAsync(e => e.Amount, ct);
        var rows = await query.OrderBy(e => e.Asset!.Tag).Skip((page - 1) * pageSize).Take(pageSize).Select(e => new EntryRow(e.Id, e.AssetId, e.Asset!.Tag, e.Asset.Name, e.Period, e.Amount, e.AccumulatedAfter, e.BookValueAfter, e.Method.ToString(), e.Currency)).ToListAsync(ct);
        var closed = await db.FiscalPeriods.AsNoTracking().AnyAsync(x => x.Period == p && x.Status == PeriodStatus.Closed, ct);
        return new EntryPage(rows, page, pageSize, total, sum, closed ? "Closed" : "Open", p);
    }

    public async Task<List<PeriodRow>> PeriodsAsync(CancellationToken ct = default)
    {
        var grouped = await db.DepreciationEntries.AsNoTracking().GroupBy(e => e.Period).Select(g => new { Period = g.Key, N = g.Count(), Sum = g.Sum(e => e.Amount) }).OrderByDescending(g => g.Period).Take(60).ToListAsync(ct);
        var closed = (await db.FiscalPeriods.AsNoTracking().Where(p => p.Status == PeriodStatus.Closed).Select(p => p.Period).ToListAsync(ct)).ToHashSet();
        return grouped.Select(g => new PeriodRow(g.Period, closed.Contains(g.Period) ? "Closed" : "Open", g.N, g.Sum)).ToList();
    }

    public async Task ClosePeriodAsync(DateOnly period, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var p = DepreciationCalculator.PeriodOf(period);
        if (p >= DepreciationCalculator.PeriodOf(Today)) throw DomainException.Conflict("Only a month that has ended can be closed.");
        if (!await db.DepreciationEntries.AnyAsync(e => e.Period == p, ct)) throw DomainException.Conflict("Nothing was run for that month. Run depreciation first.");
        var fp = await db.FiscalPeriods.FirstOrDefaultAsync(x => x.Period == p, ct);
        if (fp is { Status: PeriodStatus.Closed }) throw DomainException.Conflict("That month is already closed.");
        if (fp is null) { fp = new FiscalPeriod { Period = p }; db.FiscalPeriods.Add(fp); }
        fp.Status = PeriodStatus.Closed; fp.ClosedAt = clock.UtcNow; fp.ClosedBy = actor.UserId;
        audit.Record("finance.period_close", "finance", p.ToString("yyyy-MM"), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task<string> ExportAsync(DateOnly? period, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var p = DepreciationCalculator.PeriodOf(period ?? Today);
        var sb = new StringBuilder("period,tag,name,method,currency,depreciation,accumulated,book_value\r\n");
        for (var page = 1; page <= 1000; page++)
        {
            var chunk = await EntriesAsync(p, null, page, 100, ct);
            foreach (var r in chunk.Data)
                sb.Append(string.Join(',', new[] { r.Period.ToString("yyyy-MM"), r.Tag, r.Name, r.Method, r.Currency, r.Amount.ToString(CultureInfo.InvariantCulture), r.AccumulatedAfter.ToString(CultureInfo.InvariantCulture), r.BookValueAfter.ToString(CultureInfo.InvariantCulture) }.Select(AssetImportService.Csv))).Append("\r\n");
            if (page * 100 >= chunk.Total) break;
        }
        audit.Record("finance.export", "finance", p.ToString("yyyy-MM"), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
        return sb.ToString();
    }

    public async Task<FinanceSummary> SummaryAsync(CancellationToken ct = default)
    {
        var threshold = (await SettingsAsync(ct)).CapitalizationThreshold;
        var live = db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null && a.Status != AssetStatus.Disposed && a.Status != AssetStatus.WrittenOff);
        var depreciating = await live.CountAsync(a => a.DepreciationMethod != DepreciationMethod.None, ct);
        var below = await live.CountAsync(a => a.AcquisitionCost != null && a.AcquisitionCost < threshold, ct);
        var noPolicy = await live.CountAsync(a => a.DepreciationMethod == DepreciationMethod.None && a.AcquisitionCost != null && a.AcquisitionCost >= threshold, ct);
        var costs = await live.Where(a => a.AcquisitionCost != null).GroupBy(a => a.Currency).Select(g => new { Cur = g.Key, Cost = g.Sum(a => a.AcquisitionCost!.Value) }).ToListAsync(ct);
        var liveIds = live.Select(a => a.Id);
        var accs = await db.DepreciationEntries.AsNoTracking().Where(e => liveIds.Contains(e.AssetId)).GroupBy(e => e.Currency).Select(g => new { Cur = g.Key, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        var totals = costs.Select(c => { var acc = accs.FirstOrDefault(x => x.Cur == c.Cur)?.Sum ?? 0m; return new CurrencyTotal(c.Cur, c.Cost, acc, c.Cost - acc); }).OrderBy(t => t.Currency).ToList();
        return new FinanceSummary(depreciating, below, noPolicy, totals);
    }

    // ───────── disposals ─────────
    public async Task<PagedResult<DisposalRow>> DisposalsAsync(string? status, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.Disposals.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<DisposalStatus>(status, true, out var st)) throw DomainException.Validation("Unknown status.", new Dictionary<string, string> { ["status"] = "Use requested, approved, rejected or all." });
            q = q.Where(d => d.Status == st);
        }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(d => d.RequestedAt).Skip((page - 1) * pageSize).Take(pageSize).Select(d => new { d, Tag = d.Asset!.Tag, d.Asset.Name }).ToListAsync(ct);
        var ids = rows.SelectMany(r => new[] { r.d.RequestedBy, r.d.DecidedBy }).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        string? N(Guid? g) => g is { } x && names.TryGetValue(x, out var n) ? n : null;
        return new PagedResult<DisposalRow>(rows.Select(r => new DisposalRow(r.d.Id, r.d.AssetId, r.Tag, r.Name, r.d.Kind.ToString(), r.d.DisposalDate, r.d.Proceeds, r.d.Currency, r.d.Note, r.d.Status.ToString(), N(r.d.RequestedBy), r.d.RequestedAt,
            N(r.d.DecidedBy), r.d.DecidedAt, r.d.DecisionNote, r.d.BookValueAtDisposal, r.d.GainLoss)).ToList(), page, pageSize, total);
    }

    public async Task<DisposalRow> RequestDisposalAsync(Guid assetId, RequestDisposal req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        if (!Enum.TryParse<DisposalKind>(req.Kind, true, out var kind)) f["kind"] = "Use Sold, Donated, Scrapped or Lost.";
        if (req.Date is null || req.Date > Today) f["date"] = "Choose the date it left (today or earlier).";
        if (req.Proceeds is null or < 0 or > 9_999_999_999_999m) f["proceeds"] = "Enter an amount of zero or more (zero if nothing was received).";
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if (note is { Length: > 500 }) f["note"] = "Use at most 500 characters.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var a = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null || a.Status != AssetStatus.PendingDisposal) throw DomainException.Conflict("Only an asset that is pending disposal can be disposed of. Change its status first.");
        if (a.HolderUserId is not null) throw DomainException.Conflict("Check the asset in first.");
        if (a.AcquisitionDate is { } acq && req.Date < acq) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["date"] = "It can't leave before it was acquired." });
        if (await db.Disposals.AnyAsync(d => d.AssetId == assetId && d.Status == DisposalStatus.Requested, ct)) throw DomainException.Conflict("There is already an open disposal request for this asset.");
        var d = new Disposal { AssetId = assetId, Kind = kind, DisposalDate = req.Date!.Value, Proceeds = req.Proceeds!.Value, Currency = a.Currency, Note = note, RequestedBy = actor.UserId, RequestedAt = clock.UtcNow };
        db.Disposals.Add(d);
        audit.Record("disposal.request", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["kind"] = kind.ToString() });
        await notify.DisposalRequestedAsync(actor.UserId, $"{a.Tag} {a.Name}", kind.ToString(), ct);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { throw DomainException.Conflict("There is already an open disposal request for this asset."); }
        return (await DisposalsAsync("all", 1, 100, ct)).Data.First(x => x.Id == d.Id);
    }

    public async Task DecideDisposalAsync(Guid id, bool approve, DecideDisposal? body, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var note = body?.Note?.Trim();
        if (note is { Length: > 500 }) throw DomainException.Validation("The note is too long.", new Dictionary<string, string> { ["note"] = "Use at most 500 characters." });
        var d = await db.Disposals.Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Disposal");
        if (d.Status != DisposalStatus.Requested) throw DomainException.Conflict("This request was already decided.");
        if (d.RequestedBy == actor.UserId)
        {
            audit.Record(approve ? "disposal.approve" : "disposal.reject", "asset", d.AssetId.ToString(), Outcome.Denied, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["reason"] = "own request" });
            await db.SaveChangesAsync(ct);
            throw DomainException.DeniedBecause("You can't decide your own request. Ask someone else.");
        }
        var a = d.Asset!;
        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow; d.DecidedBy = actor.UserId; d.DecidedAt = now; d.DecisionNote = note;
            if (!approve) d.Status = DisposalStatus.Rejected;
            else
            {
                if (a.Status != AssetStatus.PendingDisposal || a.ArchivedAt is not null || a.HolderUserId is not null) throw DomainException.Conflict("The asset is no longer pending disposal. Reject this request.");
                // depreciate right up to the month it left, then fix its book value
                var last = DepreciationCalculator.PeriodOf(d.DisposalDate);
                if (Eligibility(a, (await SettingsAsync(ct)).CapitalizationThreshold).Eligible)
                {
                    await RunForAssetAsync(a, last, actor, ct);
                    await db.SaveChangesAsync(ct);
                }
                var acc = await db.DepreciationEntries.Where(e => e.AssetId == a.Id && e.Period <= last).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
                var book = (a.AcquisitionCost ?? 0m) - acc; if (book < 0) book = 0;
                d.Status = DisposalStatus.Approved; d.BookValueAtDisposal = book; d.GainLoss = d.Proceeds - book;
                var from = a.Status; a.Status = AssetStatus.Disposed; a.Stage = AssetStage.Retirement; a.Version++; a.UpdatedAt = now; a.UpdatedBy = actor.UserId;
                db.AssetEvents.Add(new AssetEvent { AssetId = a.Id, Ts = now, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "disposed", FromStatus = from.ToString(), ToStatus = a.Status.ToString(), Reason = $"{d.Kind} on {d.DisposalDate:yyyy-MM-dd}{(note is null ? "" : ": " + note)}" });
            }
            audit.Record(approve ? "disposal.approve" : "disposal.reject", "asset", a.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["kind"] = d.Kind.ToString() });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    /// <summary>Same month-by-month rule as the full run, for one asset (used when it leaves the books mid-schedule).</summary>
    private async Task RunForAssetAsync(Asset a, DateOnly upTo, SessionPrincipal actor, CancellationToken ct)
    {
        var sched = DepreciationCalculator.Schedule(a.AcquisitionCost!.Value, a.ResidualValue, a.UsefulLifeMonths!.Value, a.DepreciationMethod);
        var start = DepreciationCalculator.PeriodOf(a.DepreciationStart!.Value);
        var last = Math.Min(DepreciationCalculator.MonthsBetween(start, upTo), sched.Count - 1);
        var existing = (await db.DepreciationEntries.AsNoTracking().Where(e => e.AssetId == a.Id).Select(e => e.Period).ToListAsync(ct)).ToHashSet();
        var closed = (await db.FiscalPeriods.AsNoTracking().Where(p => p.Status == PeriodStatus.Closed).Select(p => p.Period).ToListAsync(ct)).ToHashSet();
        var acc = 0m;
        for (var k = 0; k <= last; k++)
        {
            var p = start.AddMonths(k); acc += sched[k];
            if (existing.Contains(p) || closed.Contains(p)) continue;
            db.DepreciationEntries.Add(new DepreciationEntry { AssetId = a.Id, Period = p, Amount = sched[k], AccumulatedAfter = acc, BookValueAfter = a.AcquisitionCost.Value - acc, Method = a.DepreciationMethod, Currency = a.Currency, CreatedAt = clock.UtcNow, CreatedBy = actor.UserId });
        }
    }
}
