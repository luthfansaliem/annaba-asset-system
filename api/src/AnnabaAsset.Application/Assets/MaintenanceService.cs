using System.Text.Json;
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

public sealed record ChecklistStep(string Text, bool Done);
public sealed record CreateWorkOrder(Guid? AssetId, string? Title, string? Description, string? Priority, DateOnly? DueDate, Guid? AssignedTo, List<string>? Checklist);
public sealed record AssignWorkOrder(Guid? AssignedTo);
public sealed record CompleteWorkOrder(string? Resolution);
public sealed record CancelWorkOrder(string? Reason);
/// <summary>Either one step (<c>Index</c> + <c>Done</c>, preferred: applied to the latest state, so quick ticks never undo each other) or the whole list (<c>Steps</c>).</summary>
public sealed record SetChecklist(List<ChecklistStep>? Steps, int? Index = null, bool? Done = null);
public sealed record AddCost(string? Kind, string? Description, decimal? Amount, string? Currency, decimal? Hours);
public sealed record WorkOrderListItem(Guid Id, string Number, Guid AssetId, string AssetTag, string AssetName, string Title, string Kind, string Priority, string Status, DateOnly? DueDate,
    Guid? AssignedTo, string? AssignedToName, bool Overdue, DateTimeOffset CreatedAt);
public sealed record WorkOrderCostItem(Guid Id, string Kind, string Description, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Amount, string Currency, decimal? Hours, DateTimeOffset CreatedAt, string? ByName);
public sealed record WorkOrderDetail(Guid Id, string Number, Guid AssetId, string AssetTag, string AssetName, string AssetStatus, string Title, string? Description, string Kind, string Priority, string Status, DateOnly? DueDate,
    Guid? AssignedTo, string? AssignedToName, string? RequestedByName, bool Overdue, List<ChecklistStep> Checklist, string? Resolution, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, DateTimeOffset? ClosedAt,
    Guid? ScheduleId, int Version, List<WorkOrderCostItem> Costs, decimal? TotalHours, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CostItem>? CostTotals);
/// <summary><c>EveryMeter</c> adds "or every so many km/hours, whichever comes first"; <c>FirstDueMeter</c> sets the first due reading (default: the current reading plus the interval).</summary>
public sealed record SaveSchedule(Guid? AssetId, string? Title, int? EveryDays, int? LeadDays, DateOnly? FirstDueDate, string? Priority, Guid? AssignedTo, List<string>? Checklist, bool? Active, int? Version,
    int? EveryMeter = null, int? LeadMeter = null, decimal? FirstDueMeter = null);
public sealed record ScheduleItem(Guid Id, Guid AssetId, string AssetTag, string AssetName, string Title, int EveryDays, int LeadDays, DateOnly NextDueDate, bool Active, string Priority, Guid? AssignedTo, string? AssignedToName, List<string> Checklist, int Version,
    int? EveryMeter = null, int LeadMeter = 0, decimal? NextDueMeter = null, string MeterUnit = "None", decimal? MeterValue = null);
public sealed record MaintenanceSummary(int Open, int InProgress, int Overdue, int CompletedLast30Days, double? MttrHours, int CorrectiveCompleted90, double? PmCompliancePercent, int PmDue90,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CostItem>? CostLast90Days);

/// <summary>
/// PRD MNT-001…006. Work orders (corrective by hand, preventive from schedules), a checklist, costs, and the asset's status following the work.
/// Money is only shown to people who may see costs. Starting work puts a shelved asset into maintenance and finishing it puts it back.
/// </summary>
public sealed class MaintenanceService(IAppDb db, IClock clock, AuditWriter audit, AuthorizationService authz, ITenantContext tenant, AssetNotifier notify)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly WorkOrderStatus[] Active = [WorkOrderStatus.Open, WorkOrderStatus.Assigned, WorkOrderStatus.InProgress];
    private static readonly AssetStatus[] Workable = [AssetStatus.InStock, AssetStatus.InUse, AssetStatus.InMaintenance, AssetStatus.PendingDisposal];

    // ───────── reads ─────────
    public async Task<PagedResult<WorkOrderListItem>> ListAsync(string? view, Guid? assetId, bool mine, string? q, int page, int pageSize, SessionPrincipal actor, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.WorkOrders.AsNoTracking().AsQueryable();
        query = (view ?? "active").ToLowerInvariant() switch
        {
            "active" => query.Where(w => Active.Contains(w.Status)),
            "open" => query.Where(w => w.Status == WorkOrderStatus.Open || w.Status == WorkOrderStatus.Assigned),
            "inprogress" => query.Where(w => w.Status == WorkOrderStatus.InProgress),
            "toclose" => query.Where(w => w.Status == WorkOrderStatus.Completed),
            "done" => query.Where(w => w.Status == WorkOrderStatus.Completed || w.Status == WorkOrderStatus.Closed),
            "all" => query,
            _ => throw DomainException.Validation("Unknown view.", new Dictionary<string, string> { ["view"] = "Use active, open, inprogress, toclose, done or all." }),
        };
        if (assetId is { } a) query = query.Where(w => w.AssetId == a);
        if (mine) query = query.Where(w => w.AssignedTo == actor.UserId);
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim().ToLowerInvariant(); query = query.Where(w => w.Number.ToLower().Contains(t) || w.Title.ToLower().Contains(t) || w.Asset!.Tag.ToLower().Contains(t) || w.Asset.Name.ToLower().Contains(t)); }
        var total = await query.CountAsync(ct);
        var today = Today();
        var rows = await query.OrderBy(w => w.Status == WorkOrderStatus.Completed || w.Status == WorkOrderStatus.Closed || w.Status == WorkOrderStatus.Cancelled).ThenByDescending(w => w.Priority == WorkOrderPriority.Urgent)
            .ThenBy(w => w.DueDate == null).ThenBy(w => w.DueDate).ThenByDescending(w => w.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(w => new WorkOrderListItem(w.Id, w.Number, w.AssetId, w.Asset!.Tag, w.Asset.Name, w.Title, w.Kind.ToString(), w.Priority.ToString(), w.Status.ToString(), w.DueDate, w.AssignedTo, w.Assignee != null ? w.Assignee.Name : null,
                w.DueDate != null && w.DueDate < today && (w.Status == WorkOrderStatus.Open || w.Status == WorkOrderStatus.Assigned || w.Status == WorkOrderStatus.InProgress), w.CreatedAt)).ToListAsync(ct);
        return new PagedResult<WorkOrderListItem>(rows, page, pageSize, total);
    }

    public async Task<WorkOrderDetail> GetAsync(Guid id, SessionPrincipal actor, CancellationToken ct = default)
    {
        var w = await db.WorkOrders.AsNoTracking().Include(x => x.Asset).Include(x => x.Assignee).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Work order");
        var canCost = await CanSeeCostAsync(actor, ct);
        var costs = await db.WorkOrderCosts.AsNoTracking().Where(c => c.WorkOrderId == id).OrderBy(c => c.CreatedAt).ToListAsync(ct);
        var uids = costs.Select(c => c.CreatedBy).Append(w.RequestedBy).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        string? N(Guid? g) => g is { } x && names.TryGetValue(x, out var n) ? n : null;
        List<CostItem>? totals = canCost ? costs.GroupBy(c => c.Currency).Select(g => new CostItem(g.Key, g.Sum(c => c.Amount))).OrderBy(c => c.Currency).ToList() : null;
        return new WorkOrderDetail(w.Id, w.Number, w.AssetId, w.Asset!.Tag, w.Asset.Name, w.Asset.Status.ToString(), w.Title, w.Description, w.Kind.ToString(), w.Priority.ToString(), w.Status.ToString(), w.DueDate, w.AssignedTo, w.Assignee?.Name,
            N(w.RequestedBy), w.DueDate is { } d && d < Today() && Active.Contains(w.Status), Steps(w.ChecklistJson), w.Resolution, w.CreatedAt, w.StartedAt, w.CompletedAt, w.ClosedAt, w.ScheduleId, w.Version,
            costs.Select(c => new WorkOrderCostItem(c.Id, c.Kind.ToString(), c.Description, canCost ? c.Amount : null, c.Currency, c.Hours, c.CreatedAt, N(c.CreatedBy))).ToList(),
            costs.Where(c => c.Hours != null).Sum(c => c.Hours), totals);
    }

    public async Task<MaintenanceSummary> SummaryAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var today = Today(); var now = clock.UtcNow; var since30 = now.AddDays(-30); var since90 = now.AddDays(-90); var day90 = today.AddDays(-90);
        var open = await db.WorkOrders.CountAsync(w => w.Status == WorkOrderStatus.Open || w.Status == WorkOrderStatus.Assigned, ct);
        var progress = await db.WorkOrders.CountAsync(w => w.Status == WorkOrderStatus.InProgress, ct);
        var overdue = await db.WorkOrders.CountAsync(w => w.DueDate != null && w.DueDate < today && Active.Contains(w.Status), ct);
        var done30 = await db.WorkOrders.CountAsync(w => w.CompletedAt != null && w.CompletedAt >= since30, ct);
        var cm = await db.WorkOrders.AsNoTracking().Where(w => w.Kind == WorkOrderKind.Corrective && w.StartedAt != null && w.CompletedAt != null && w.CompletedAt >= since90).Select(w => new { w.StartedAt, w.CompletedAt }).ToListAsync(ct);
        double? mttr = cm.Count == 0 ? null : Math.Round(cm.Average(x => (x.CompletedAt!.Value - x.StartedAt!.Value).TotalHours), 1);
        // preventive compliance: of the orders that fell due in the last 90 days and are finished or past due, how many were finished on or before their due date?
        var pm = await db.WorkOrders.AsNoTracking().Where(w => w.Kind == WorkOrderKind.Preventive && w.DueDate != null && w.DueDate >= day90 && w.DueDate <= today && w.Status != WorkOrderStatus.Cancelled)
            .Select(w => new { w.DueDate, w.CompletedAt, w.Status }).ToListAsync(ct);
        var onTime = pm.Count(x => x.CompletedAt != null && DateOnly.FromDateTime(x.CompletedAt.Value.UtcDateTime) <= x.DueDate!.Value);
        double? compliance = pm.Count == 0 ? null : Math.Round(100.0 * onTime / pm.Count, 1);
        List<CostItem>? cost = null;
        if (await CanSeeCostAsync(actor, ct))
        {
            var ids = db.WorkOrders.Where(w => w.CreatedAt >= since90).Select(w => w.Id);
            cost = (await db.WorkOrderCosts.AsNoTracking().Where(c => ids.Contains(c.WorkOrderId)).GroupBy(c => c.Currency).Select(g => new { Cur = g.Key, Sum = g.Sum(c => c.Amount) }).ToListAsync(ct))
                .Select(x => new CostItem(x.Cur, x.Sum)).OrderBy(x => x.Currency).ToList();
        }
        return new MaintenanceSummary(open, progress, overdue, done30, mttr, cm.Count, compliance, pm.Count, cost);
    }

    /// <summary>Active people whose roles let them do maintenance work (the choices when assigning).</summary>
    public async Task<List<HolderOption>> AssigneesAsync(CancellationToken ct = default)
        => await db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active && u.UserRoles.Any(ur => ur.Role!.ArchivedAt == null && ur.Role.Permissions.Any(p => p.PermissionKey == Permissions.MaintenanceExecute)))
            .OrderBy(u => u.Name).Take(100).Select(u => new HolderOption(u.Id, u.Name, u.Email, u.Profile != null ? u.Profile.Department : null)).ToListAsync(ct);

    // ───────── work order life ─────────
    public async Task<WorkOrderDetail> CreateAsync(CreateWorkOrder req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var title = (req.Title ?? "").Trim(); var desc = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        if (title.Length is < 3 or > 200) f["title"] = "Use 3–200 characters.";
        if (desc is { Length: > 2000 }) f["description"] = "Use at most 2000 characters.";
        if (!TryPriority(req.Priority, out var prio)) f["priority"] = "Use Low, Medium, High or Urgent.";
        if (req.DueDate is { } dd && dd < Today().AddYears(-1)) f["dueDate"] = "That date is too far in the past.";
        var steps = CleanSteps(req.Checklist, f);
        if (req.AssetId is null) f["assetId"] = "Choose the asset.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var a = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.AssetId, ct)
            ?? throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["assetId"] = "Choose an existing asset." });
        if (a.ArchivedAt is not null || !Workable.Contains(a.Status)) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["assetId"] = "Work can't be raised on this asset in its current state." });
        if (req.AssignedTo is { } who) await CheckAssigneeAsync(who, ct);

        var id = await db.InTransactionAsync(async () =>
        {
            var w = await NewOrderAsync(a, title, desc, WorkOrderKind.Corrective, prio, req.DueDate, req.AssignedTo, steps, null, actor.UserId, actor.Email, ct);
            audit.Record("work_order.create", "work_order", w.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["number"] = w.Number, ["asset"] = a.Tag });
            if (w.AssignedTo is { } who) await notify.WorkAssignedAsync(who, actor.UserId, w.Id, w.Number, w.Title, $"{a.Tag} {a.Name}", w.DueDate, ct);
            await db.SaveChangesAsync(ct);
            return w.Id;
        }, ct);
        return await GetAsync(id, actor, ct);
    }

    public async Task AssignAsync(Guid id, AssignWorkOrder req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await LoadAsync(id, ct);
        if (w.Status is not (WorkOrderStatus.Open or WorkOrderStatus.Assigned)) throw DomainException.Conflict("Only work that hasn't started can be reassigned.");
        if (req.AssignedTo is { } who) await CheckAssigneeAsync(who, ct);
        w.AssignedTo = req.AssignedTo; w.Status = req.AssignedTo is null ? WorkOrderStatus.Open : WorkOrderStatus.Assigned; w.Version++;
        if (req.AssignedTo is { } nw) { var asset = await db.Assets.AsNoTracking().Where(x => x.Id == w.AssetId).Select(x => x.Tag + " " + x.Name).FirstAsync(ct); await notify.WorkAssignedAsync(nw, actor.UserId, w.Id, w.Number, w.Title, asset, w.DueDate, ct); }
        audit.Record("work_order.assign", "work_order", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["number"] = w.Number });
        await SaveAsync(ct);
    }

    public async Task StartAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await LoadAsync(id, ct); await RequireWorkerAsync(w, actor, ct);
        if (w.Status is not (WorkOrderStatus.Open or WorkOrderStatus.Assigned)) throw DomainException.Conflict("This work has already started or ended.");
        var a = await db.Assets.FirstAsync(x => x.Id == w.AssetId, ct);
        if (a.ArchivedAt is not null) throw DomainException.Invariant("The asset is archived.");
        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow;
            w.Status = WorkOrderStatus.InProgress; w.StartedAt = now; w.AssignedTo ??= actor.UserId; w.Version++;
            // a shelved asset goes into maintenance while it is worked on; one in someone's hands stays with them
            if (a.HolderUserId is null && a.Status != AssetStatus.InMaintenance && AssetLifecycle.CanMove(a.Status, AssetStatus.InMaintenance))
            {
                w.StatusBefore = a.Status; var from = a.Status; a.Status = AssetStatus.InMaintenance; a.Version++; a.UpdatedAt = now; a.UpdatedBy = actor.UserId;
                db.AssetEvents.Add(Event(a.Id, actor, "status_changed", from.ToString(), a.Status.ToString(), $"Work order {w.Number} started", new { workOrder = w.Number }));
            }
            else db.AssetEvents.Add(Event(a.Id, actor, "work_started", null, null, $"Work order {w.Number}: {w.Title}", new { workOrder = w.Number }));
            audit.Record("work_order.start", "work_order", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["number"] = w.Number });
            await SaveAsync(ct);
            return 0;
        }, ct);
    }

    public async Task SetChecklistAsync(Guid id, SetChecklist req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        if (req.Index is { } index)
        {
            if (req.Done is not { } done) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["done"] = "Say whether the step is done." });
            // One step at a time, applied to the row as it is now (locked), so two quick ticks - or two people - never overwrite each other.
            await db.InTransactionAsync(async () =>
            {
                await db.ExecuteSqlAsync($"SELECT id FROM work_orders WHERE id = {id} FOR UPDATE", ct);
                var w = await LoadAsync(id, ct); await RequireWorkerAsync(w, actor, ct);
                if (w.Status != WorkOrderStatus.InProgress) throw DomainException.Conflict("The checklist can be ticked while the work is in progress.");
                var steps = Steps(w.ChecklistJson);
                if (index < 0 || index >= steps.Count) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["index"] = "Only tick or untick the existing steps." });
                if (steps[index].Done == done) return 0;
                steps[index] = steps[index] with { Done = done };
                w.ChecklistJson = JsonSerializer.Serialize(steps, Json); w.Version++;
                await SaveAsync(ct);
                return 0;
            }, ct);
            return;
        }
        await SetWholeChecklistAsync(id, req, actor, ct);
    }

    private async Task SetWholeChecklistAsync(Guid id, SetChecklist req, SessionPrincipal actor, CancellationToken ct)
    {
        var w = await LoadAsync(id, ct); await RequireWorkerAsync(w, actor, ct);
        if (w.Status != WorkOrderStatus.InProgress) throw DomainException.Conflict("The checklist can be ticked while the work is in progress.");
        var current = Steps(w.ChecklistJson);
        var incoming = req.Steps ?? [];
        // only ticking is allowed here: the steps themselves were fixed when the order was raised
        if (incoming.Count != current.Count || incoming.Zip(current).Any(p => p.First.Text != p.Second.Text)) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["steps"] = "Only tick or untick the existing steps." });
        w.ChecklistJson = JsonSerializer.Serialize(incoming.Select(s => new ChecklistStep(s.Text, s.Done)), Json); w.Version++;
        await SaveAsync(ct);
    }

    public async Task CompleteAsync(Guid id, CompleteWorkOrder req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await LoadAsync(id, ct); await RequireWorkerAsync(w, actor, ct);
        var resolution = (req.Resolution ?? "").Trim();
        if (resolution.Length is < 3 or > 2000) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["resolution"] = "Say what was done (3–2000 characters)." });
        if (w.Status != WorkOrderStatus.InProgress) throw DomainException.Conflict("Only work in progress can be completed.");
        var open = Steps(w.ChecklistJson).Count(s => !s.Done);
        if (open > 0) throw DomainException.Invariant($"{open} checklist step(s) are not done yet.");
        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow;
            w.Status = WorkOrderStatus.Completed; w.CompletedAt = now; w.Resolution = resolution; w.Version++;
            await ReleaseAssetAsync(w, actor, "completed", ct);
            audit.Record("work_order.complete", "work_order", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["number"] = w.Number });
            await SaveAsync(ct);
            return 0;
        }, ct);
    }

    public async Task CloseAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await LoadAsync(id, ct);
        if (w.Status != WorkOrderStatus.Completed) throw DomainException.Conflict("Only completed work can be closed.");
        w.Status = WorkOrderStatus.Closed; w.ClosedAt = clock.UtcNow; w.Version++;
        audit.Record("work_order.close", "work_order", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["number"] = w.Number });
        await SaveAsync(ct);
    }

    public async Task CancelAsync(Guid id, CancelWorkOrder req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await LoadAsync(id, ct); var reason = (req.Reason ?? "").Trim();
        if (reason.Length is < 3 or > 500) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["reason"] = "Say why (3–500 characters)." });
        if (!Active.Contains(w.Status)) throw DomainException.Conflict("Only work that is still open can be cancelled.");
        await db.InTransactionAsync(async () =>
        {
            var wasRunning = w.Status == WorkOrderStatus.InProgress;
            w.Status = WorkOrderStatus.Cancelled; w.Resolution = $"Cancelled: {reason}"; w.Version++;
            if (wasRunning) await ReleaseAssetAsync(w, actor, "cancelled", ct);
            audit.Record("work_order.cancel", "work_order", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["number"] = w.Number });
            await SaveAsync(ct);
            return 0;
        }, ct);
    }

    public async Task AddCostAsync(Guid id, AddCost req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await LoadAsync(id, ct); await RequireWorkerAsync(w, actor, ct);
        var f = new Dictionary<string, string>();
        var desc = (req.Description ?? "").Trim();
        if (!Enum.TryParse<WorkOrderCostKind>(req.Kind, true, out var kind)) f["kind"] = "Use Labor, Parts, Vendor or Other.";
        if (desc.Length is < 2 or > 200) f["description"] = "Use 2–200 characters.";
        if (req.Amount is null or < 0 or > 9_999_999_999m) f["amount"] = "Enter an amount of zero or more.";
        if (req.Hours is < 0 or > 9999) f["hours"] = "Enter hours of zero or more.";
        var cur = (req.Currency ?? "IDR").Trim().ToUpperInvariant();
        if (cur.Length != 3 || !cur.All(char.IsAsciiLetterUpper)) f["currency"] = "Use a 3-letter currency code.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (w.Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled) throw DomainException.Conflict("Costs can't be added to closed or cancelled work.");
        db.WorkOrderCosts.Add(new WorkOrderCost { WorkOrderId = id, Kind = kind, Description = desc, Amount = req.Amount!.Value, Currency = cur, Hours = req.Hours, CreatedAt = clock.UtcNow, CreatedBy = actor.UserId });
        audit.Record("work_order.cost", "work_order", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["number"] = w.Number, ["kind"] = kind.ToString() }); // the amount stays out of the audit trail
        await db.SaveChangesAsync(ct);
    }

    // ───────── schedules ─────────
    public async Task<List<ScheduleItem>> SchedulesAsync(Guid? assetId, CancellationToken ct = default)
    {
        var q = db.MaintenanceSchedules.AsNoTracking().AsQueryable();
        if (assetId is { } a) q = q.Where(s => s.AssetId == a);
        var rows = await q.OrderBy(s => s.NextDueDate).Take(500).Select(s => new { s, Tag = s.Asset!.Tag, AssetName = s.Asset.Name, s.Asset.MeterUnit, s.Asset.MeterValue }).ToListAsync(ct);
        var who = rows.Where(r => r.s.AssignedTo != null).Select(r => r.s.AssignedTo!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => who.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return rows.Select(r => new ScheduleItem(r.s.Id, r.s.AssetId, r.Tag, r.AssetName, r.s.Title, r.s.EveryDays, r.s.LeadDays, r.s.NextDueDate, r.s.Active, r.s.Priority.ToString(), r.s.AssignedTo,
            r.s.AssignedTo is { } g && names.TryGetValue(g, out var n) ? n : null, Steps(r.s.ChecklistJson).Select(x => x.Text).ToList(), r.s.Version,
            r.s.EveryMeter, r.s.LeadMeter, r.s.NextDueMeter, r.MeterUnit.ToString(), r.MeterValue)).ToList();
    }

    public async Task<ScheduleItem> CreateScheduleAsync(SaveSchedule req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var (title, prio, steps, a) = await ValidateScheduleAsync(req, null, ct);
        var s = new MaintenanceSchedule { AssetId = a.Id, Title = title, EveryDays = req.EveryDays!.Value, LeadDays = req.LeadDays ?? 7, NextDueDate = req.FirstDueDate!.Value, Priority = prio, AssignedTo = req.AssignedTo,
            ChecklistJson = JsonSerializer.Serialize(steps.Select(t => new ChecklistStep(t, false)), Json), CreatedAt = clock.UtcNow, CreatedBy = actor.UserId, Active = true };
        SetMeter(s, req, a);
        db.MaintenanceSchedules.Add(s);
        var meta = new Dictionary<string, string> { ["asset"] = a.Tag, ["everyDays"] = s.EveryDays.ToString() };
        if (s.EveryMeter is { } em) meta["everyMeter"] = $"{em} {a.MeterUnit}";
        audit.Record("maintenance_schedule.create", "maintenance_schedule", s.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, meta);
        await db.SaveChangesAsync(ct);
        if (s.EveryMeter is not null) await GenerateDueAsync(false, ct, a.Id); // already within reach on the meter: raise it now
        return (await SchedulesAsync(a.Id, ct)).First(x => x.Id == s.Id);
    }

    public async Task<ScheduleItem> UpdateScheduleAsync(Guid id, SaveSchedule req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var s = await db.MaintenanceSchedules.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Schedule");
        AssetMasterService.CheckVersion(s.Version, req.Version);
        var (title, prio, steps, a) = await ValidateScheduleAsync(req with { AssetId = s.AssetId }, s, ct);
        s.Title = title; s.EveryDays = req.EveryDays!.Value; s.LeadDays = req.LeadDays ?? s.LeadDays; s.NextDueDate = req.FirstDueDate ?? s.NextDueDate; s.Priority = prio; s.AssignedTo = req.AssignedTo;
        s.ChecklistJson = JsonSerializer.Serialize(steps.Select(t => new ChecklistStep(t, false)), Json); if (req.Active is { } on) s.Active = on; s.Version++;
        SetMeter(s, req, a);
        audit.Record("maintenance_schedule.update", "maintenance_schedule", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        if (s.EveryMeter is not null && s.Active) await GenerateDueAsync(false, ct, a.Id);
        return (await SchedulesAsync(a.Id, ct)).First(x => x.Id == id);
    }

    /// <summary>
    /// Turns every schedule that has come within its lead time - by date, or by the asset's meter reading - into a preventive work order, then moves the schedule on.
    /// By date: once per due date (a unique index backs this up). By meter: once per due reading, and not while an earlier order from the same schedule is still open.
    /// Whichever comes first restarts the other: a service done for the km also restarts the months, and the other way round.
    /// Safe to run from several instances and to run twice. Called by the background worker (all organisations), by "Generate now" (the signed-in organisation),
    /// and right after a meter reading or a schedule change (one asset).
    /// </summary>
    public async Task<int> GenerateDueAsync(bool allTenants, CancellationToken ct = default, Guid? assetId = null)
    {
        var today = Today(); var made = 0;
        var query = db.MaintenanceSchedules.AsNoTracking().AsQueryable();
        if (allTenants) query = query.IgnoreQueryFilters();
        if (assetId is { } only) query = query.Where(s => s.AssetId == only);
        var byDate = (await query.Where(s => s.Active && s.NextDueDate <= today.AddDays(30)).Select(s => new { s.Id, s.TenantId, s.NextDueDate, s.NextDueMeter, s.LeadDays }).ToListAsync(ct))
            .Where(s => s.NextDueDate.AddDays(-s.LeadDays) <= today).Select(s => (s.Id, s.TenantId, s.NextDueDate, s.NextDueMeter));
        var byMeter = (await query.Where(s => s.Active && s.EveryMeter != null && s.NextDueMeter != null && s.Asset!.MeterValue != null && s.Asset.MeterValue >= s.NextDueMeter - s.LeadMeter)
            .Select(s => new { s.Id, s.TenantId, s.NextDueDate, s.NextDueMeter }).ToListAsync(ct)).Select(s => (s.Id, s.TenantId, s.NextDueDate, s.NextDueMeter));
        var due = byDate.Concat(byMeter).DistinctBy(d => d.Id).ToList();
        foreach (var d in due)
        {
            var active = await db.Tenants.AsNoTracking().AnyAsync(t => t.Id == d.TenantId && t.Status == TenantStatus.Active, ct);
            if (!active) continue;
            using var _ = allTenants ? tenant.Switch(d.TenantId) : null;
            try
            {
                db.ResetTracking();
                var s = await db.MaintenanceSchedules.Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == d.Id && x.NextDueDate == d.NextDueDate && x.NextDueMeter == d.NextDueMeter, ct);
                if (s is null) continue; // someone else took it
                var system = new SessionPrincipal(Guid.Empty, Guid.Empty, "system (scheduled)", "System", false, false, null);
                var a = s.Asset!;
                var dateHit = s.NextDueDate.AddDays(-s.LeadDays) <= today;
                var meterHit = s.EveryMeter is not null && s.NextDueMeter is { } dm && a.MeterValue is { } mv && mv >= dm - s.LeadMeter;
                if (!dateHit && !meterHit) continue;
                await db.InTransactionAsync(async () =>
                {
                    // by date the order is due on the date; by meter it is due today when the reading is already there, otherwise after the usual lead time
                    var dueOn = dateHit ? s.NextDueDate : a.MeterValue >= s.NextDueMeter ? today : today.AddDays(Math.Max(1, s.LeadDays));
                    if (a.ArchivedAt is null && Workable.Contains(a.Status))
                    {
                        var exists = await db.WorkOrders.AnyAsync(w => w.ScheduleId == s.Id && (w.DueDate == dueOn || (!dateHit && Active.Contains(w.Status))), ct);
                        if (!exists)
                        {
                            var assignee = s.AssignedTo;
                            if (assignee is { } u && !await db.Users.AnyAsync(x => x.Id == u && x.Status == UserStatus.Active, ct)) assignee = null;
                            var unit = AssetMeterService.Unit(a.MeterUnit);
                            var why = s.NextDueMeter is { } at && a.MeterValue is { } now
                                ? $"Due at {AssetMeterService.Show(at)} {unit} or {s.NextDueDate:yyyy-MM-dd}, whichever comes first. Meter now {AssetMeterService.Show(now)} {unit}."
                                : null;
                            var w = await NewOrderAsync(a, s.Title, why, WorkOrderKind.Preventive, s.Priority, dueOn, assignee, Steps(s.ChecklistJson).Select(x => x.Text).ToList(), s.Id, null, system.Email, ct);
                            var meta = new Dictionary<string, string> { ["number"] = w.Number, ["schedule"] = s.Id.ToString(), ["trigger"] = dateHit ? "date" : "meter" };
                            audit.Record("work_order.create", "work_order", w.Id.ToString(), Outcome.Success, new ClientInfo(null, null, null), null, system.Email, meta);
                            made++;
                        }
                    }
                    s.LastGeneratedFor = dueOn;
                    if (dateHit)
                    {
                        var next = s.NextDueDate.AddDays(s.EveryDays);
                        while (next <= today) next = next.AddDays(s.EveryDays); // skip periods that were missed instead of flooding the queue
                        s.NextDueDate = next;
                    }
                    else s.NextDueDate = dueOn.AddDays(s.EveryDays); // the km came first: the months start again from this service
                    if (s.EveryMeter is { } every && s.NextDueMeter is { } at2)
                    {
                        var reading = a.MeterValue ?? at2;
                        decimal nextMeter;
                        if (meterHit) { nextMeter = at2 + every; while (nextMeter - s.LeadMeter <= reading) nextMeter += every; } // skip intervals already driven past
                        else nextMeter = Math.Max(at2, reading + every); // the date came first: the km start again from today's reading
                        s.NextDueMeter = nextMeter;
                    }
                    s.Version++;
                    await db.SaveChangesAsync(ct);
                    return 0;
                }, ct);
            }
            catch (DbUpdateException) { /* another instance generated it first */ db.ResetTracking(); }
        }
        return made;
    }

    // ───────── helpers ─────────
    private DateOnly Today() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    private async Task<bool> CanSeeCostAsync(SessionPrincipal actor, CancellationToken ct) => (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsViewCost);

    private async Task<WorkOrder> LoadAsync(Guid id, CancellationToken ct) => await db.WorkOrders.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Work order");

    /// <summary>The person it is assigned to may work on it; so may anyone who manages maintenance. Others may not, even with the execute permission.</summary>
    private async Task RequireWorkerAsync(WorkOrder w, SessionPrincipal actor, CancellationToken ct)
    {
        if (w.AssignedTo == actor.UserId) return;
        if ((await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.MaintenanceManage)) return;
        throw DomainException.DeniedBecause("This work is assigned to someone else.");
    }

    private async Task CheckAssigneeAsync(Guid userId, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (u is null || u.Status != UserStatus.Active || !(await authz.GetEffectivePermissionsAsync(userId, ct)).Contains(Permissions.MaintenanceExecute))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["assignedTo"] = "Choose an active person who can do maintenance work." });
    }

    private async Task<WorkOrder> NewOrderAsync(Asset a, string title, string? desc, WorkOrderKind kind, WorkOrderPriority prio, DateOnly? due, Guid? assignee, List<string> steps, Guid? scheduleId, Guid? requestedBy, string actorLabel, CancellationToken ct)
    {
        var year = clock.UtcNow.Year; var tid = tenant.TenantId; const string key = "@WO";
        await db.ExecuteSqlAsync($"INSERT INTO asset_tag_counters (tenant_id, prefix, year, last) VALUES ({tid}, {key}, {year}, 0) ON CONFLICT DO NOTHING", ct);
        await db.ExecuteSqlAsync($"UPDATE asset_tag_counters SET last = last + 1 WHERE tenant_id = {tid} AND prefix = {key} AND year = {year}", ct);
        var last = await db.AssetTagCounters.AsNoTracking().Where(c => c.Prefix == key && c.Year == year).Select(c => c.Last).SingleAsync(ct);
        var w = new WorkOrder
        {
            Number = $"WO-{year}-{last:D6}", AssetId = a.Id, Title = title, Description = desc, Kind = kind, Priority = prio, Status = assignee is null ? WorkOrderStatus.Open : WorkOrderStatus.Assigned, RequestedBy = requestedBy,
            AssignedTo = assignee, DueDate = due, ScheduleId = scheduleId, ChecklistJson = JsonSerializer.Serialize(steps.Select(t => new ChecklistStep(t, false)), Json), CreatedAt = clock.UtcNow,
        };
        db.WorkOrders.Add(w);
        db.AssetEvents.Add(new AssetEvent { AssetId = a.Id, Ts = clock.UtcNow, ActorId = requestedBy, ActorLabel = actorLabel, Type = "work_order", Reason = $"{w.Number}: {title}", MetaJson = JsonSerializer.Serialize(new { workOrder = w.Number, kind = kind.ToString() }, Json) });
        return w;
    }

    /// <summary>Puts the asset back on the shelf when the work that put it into maintenance is over and nothing else is working on it.</summary>
    private async Task ReleaseAssetAsync(WorkOrder w, SessionPrincipal actor, string how, CancellationToken ct)
    {
        var a = await db.Assets.FirstAsync(x => x.Id == w.AssetId, ct);
        var others = await db.WorkOrders.AnyAsync(x => x.AssetId == w.AssetId && x.Id != w.Id && x.Status == WorkOrderStatus.InProgress, ct);
        if (a.Status == AssetStatus.InMaintenance && a.HolderUserId is null && !others)
        {
            var from = a.Status; a.Status = AssetStatus.InStock; a.Version++; a.UpdatedAt = clock.UtcNow; a.UpdatedBy = actor.UserId;
            db.AssetEvents.Add(Event(a.Id, actor, "status_changed", from.ToString(), a.Status.ToString(), $"Work order {w.Number} {how}", new { workOrder = w.Number }));
        }
        else db.AssetEvents.Add(Event(a.Id, actor, "work_" + how, null, null, $"Work order {w.Number}: {w.Title}", new { workOrder = w.Number }));
    }

    private async Task<(string Title, WorkOrderPriority Prio, List<string> Steps, Asset Asset)> ValidateScheduleAsync(SaveSchedule req, MaintenanceSchedule? current, CancellationToken ct)
    {
        var f = new Dictionary<string, string>();
        var title = (req.Title ?? "").Trim();
        if (title.Length is < 3 or > 200) f["title"] = "Use 3–200 characters.";
        if (req.EveryDays is null or < 1 or > 3650) f["everyDays"] = "Use 1–3650 days.";
        if (req.LeadDays is < 0 or > 365) f["leadDays"] = "Use 0–365 days.";
        if (current is null && req.FirstDueDate is null) f["firstDueDate"] = "Choose the first due date.";
        if (req.FirstDueDate is { } fd && fd < Today().AddDays(-1) && current is null) f["firstDueDate"] = "The first due date can't be in the past.";
        if (!TryPriority(req.Priority, out var prio)) f["priority"] = "Use Low, Medium, High or Urgent.";
        var steps = CleanSteps(req.Checklist, f);
        var asset = req.AssetId is null ? null : await db.Assets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == req.AssetId && (a.ArchivedAt == null || current != null), ct);
        if (asset is null) f["assetId"] = "Choose an active asset.";
        if (req.EveryMeter is { } em)
        {
            if (em is < 1 or > 1_000_000) f["everyMeter"] = "Use 1–1,000,000.";
            else if (asset is { MeterUnit: MeterUnit.None }) f["everyMeter"] = "Record a first meter reading (km or hours) on the asset before scheduling by the meter.";
            if (req.LeadMeter is { } lm && (lm < 0 || lm >= em)) f["leadMeter"] = "Use 0 up to less than the interval.";
            if (req.FirstDueMeter is { } fdm && (fdm < 0 || fdm > AssetMeterService.MaxValue)) f["firstDueMeter"] = "Enter a reading from 0 to 99,999,999.";
        }
        else if (req.LeadMeter is not null || req.FirstDueMeter is not null) f["everyMeter"] = "Set the interval in km or hours, or leave all meter fields empty.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (req.AssignedTo is { } who) await CheckAssigneeAsync(who, ct);
        return (title, prio, steps, asset!);
    }

    /// <summary>Applies the meter part of a schedule. The next due reading is kept when the interval is unchanged and no new one is given.</summary>
    private static void SetMeter(MaintenanceSchedule s, SaveSchedule req, Asset a)
    {
        if (req.EveryMeter is not { } every) { s.EveryMeter = null; s.LeadMeter = 0; s.NextDueMeter = null; return; }
        var changed = s.EveryMeter != every;
        s.EveryMeter = every; s.LeadMeter = req.LeadMeter ?? 0;
        if (req.FirstDueMeter is { } first) s.NextDueMeter = first;
        else if (changed || s.NextDueMeter is null) s.NextDueMeter = (a.MeterValue ?? 0) + every;
    }

    private static List<string> CleanSteps(List<string>? input, Dictionary<string, string> errors)
    {
        var steps = (input ?? []).Select(s => (s ?? "").Trim()).Where(s => s.Length > 0).ToList();
        if (steps.Count > 30) errors["checklist"] = "Use at most 30 steps.";
        else if (steps.Any(s => s.Length > 200)) errors["checklist"] = "Each step can have at most 200 characters.";
        return steps;
    }

    private static bool TryPriority(string? s, out WorkOrderPriority p)
    {
        if (string.IsNullOrWhiteSpace(s)) { p = WorkOrderPriority.Medium; return true; }
        return Enum.TryParse(s, true, out p) && Enum.IsDefined(p);
    }

    private static List<ChecklistStep> Steps(string json) => JsonSerializer.Deserialize<List<ChecklistStep>>(json, Json) ?? [];

    private async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
    }

    private AssetEvent Event(Guid assetId, SessionPrincipal actor, string type, string? from, string? to, string? reason, object? meta)
        => new() { AssetId = assetId, Ts = clock.UtcNow, ActorId = actor.UserId == Guid.Empty ? null : actor.UserId, ActorLabel = actor.Email, Type = type, FromStatus = from, ToStatus = to, Reason = reason, MetaJson = meta is null ? null : JsonSerializer.Serialize(meta, Json) };
}
