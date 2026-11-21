using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

public sealed record HolderOption(Guid Id, string Name, string Email, string? Department);
public sealed record HolderName(Guid Id, string Name);
public sealed record CheckOutRequest(Guid? HolderUserId, string? Condition, string? Note, DateOnly? DueDate, int? Version);
public sealed record TransferRequest(Guid? ToUserId, Guid? LocationId, Guid? CostCenterId, string? Condition, string? Note, int? Version);
public sealed record CheckInRequest(string? Condition, string? Note, int? Version);
public sealed record TransitionRequest(string? To, string? Reason, int? Version);
public sealed record AssignmentItem(Guid Id, Guid HolderUserId, string HolderName, DateTimeOffset AssignedAt, string? AssignedByName, string ConditionOut, string? NoteOut, DateOnly? DueDate,
    DateTimeOffset? ReturnedAt, string? ReturnedByName, string? ConditionIn, string? NoteIn, string? ReceiptNo = null, DateTimeOffset? AcknowledgedAt = null, string? TransferredFromName = null);
/// <summary><c>MeterUnit</c>/<c>MeterValue</c>: the odometer or hour meter the holder can update. <c>NextRenewal*</c>: the document on it that expires first.</summary>
public sealed record MyAssetItem(Guid Id, string Tag, string Name, string CategoryName, string? LocationName, DateTimeOffset AssignedAt, DateOnly? DueDate, string ConditionOut, DateOnly? WarrantyUntil, Guid AssignmentId = default, string? ReceiptNo = null, DateTimeOffset? AcknowledgedAt = null,
    string MeterUnit = "None", decimal? MeterValue = null, string? NextRenewalKind = null, string? NextRenewalTitle = null, DateOnly? NextRenewalOn = null);

/// <summary>Everything the printed handover receipt (berita acara serah terima) shows.</summary>
public sealed record HandoverReceipt(Guid Id, string? ReceiptNo, string Kind, string AssetTag, string AssetName, string? SerialNo, string CategoryName, string? ModelName, string? LocationName,
    string ToName, string? ToDepartment, string? FromName, string? GivenByName, DateTimeOffset AssignedAt, string Condition, string? Note, DateOnly? DueDate, DateTimeOffset? AcknowledgedAt, DateTimeOffset? ReturnedAt, bool CanAcknowledge);
public sealed record StatusOption(string Status, bool NeedsReason);

/// <summary>
/// PRD CUS-001/002/004/008 and LCY-001…003. Handing an asset to a person and taking it back, plus the other status moves the lifecycle table allows.
/// One person holds an asset at a time (a partial unique index backs this up); every move writes the timeline and the audit trail in the same transaction.
/// </summary>
public sealed class AssetCustodyService(IAppDb db, IClock clock, AuditWriter audit, AssetNotifier notify, ITenantContext tenant, AuthorizationService authz)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ───────── reads ─────────
    /// <summary>The people who hold at least one live asset right now, for the register's "Held by" filter. Names only: the register already shows who holds what, and an address would be new information.</summary>
    public async Task<List<HolderName>> CurrentHoldersAsync(CancellationToken ct = default)
    {
        var ids = db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null && a.HolderUserId != null).Select(a => a.HolderUserId!.Value).Distinct();
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.Name).Take(200).Select(u => new HolderName(u.Id, u.Name)).ToListAsync(ct);
    }

    public async Task<List<HolderOption>> HoldersAsync(string? q, CancellationToken ct = default)
    {
        var term = (q ?? "").Trim().ToLowerInvariant();
        var users = db.Users.AsNoTracking().Where(u => u.Status == UserStatus.Active);
        if (term.Length > 0) users = users.Where(u => u.Name.ToLower().Contains(term) || u.Email.Contains(term));
        return await users.OrderBy(u => u.Name).Take(20).Select(u => new HolderOption(u.Id, u.Name, u.Email, u.Profile != null ? u.Profile.Department : null)).ToListAsync(ct);
    }

    public async Task<List<AssignmentItem>> HistoryAsync(Guid assetId, CancellationToken ct = default)
    {
        if (!await db.Assets.AnyAsync(a => a.Id == assetId, ct)) throw DomainException.NotFound("Asset");
        var rows = await db.AssetAssignments.AsNoTracking().Where(a => a.AssetId == assetId).OrderByDescending(a => a.AssignedAt).Take(200).ToListAsync(ct);
        var ids = rows.SelectMany(r => new[] { r.HolderUserId, r.AssignedBy ?? Guid.Empty, r.ReturnedBy ?? Guid.Empty, r.TransferredFromUserId ?? Guid.Empty }).Where(i => i != Guid.Empty).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        string? N(Guid? id) => id is { } g && names.TryGetValue(g, out var n) ? n : null;
        return rows.Select(r => new AssignmentItem(r.Id, r.HolderUserId, N(r.HolderUserId) ?? "—", r.AssignedAt, N(r.AssignedBy), r.ConditionOut.ToString(), r.NoteOut, r.DueDate, r.ReturnedAt, N(r.ReturnedBy), r.ConditionIn?.ToString(), r.NoteIn, r.ReceiptNo, r.AcknowledgedAt, N(r.TransferredFromUserId))).ToList();
    }

    /// <summary>"My assets": what the signed-in person holds right now. No permission needed beyond being signed in; costs are never included.</summary>
    public async Task<List<MyAssetItem>> MineAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var rows = await db.Assets.AsNoTracking().Where(a => a.HolderUserId == actor.UserId && a.ArchivedAt == null)
            .Join(db.AssetAssignments.Where(x => x.ReturnedAt == null), a => a.Id, x => x.AssetId, (a, x) => new { a, x })
            .OrderBy(r => r.a.Name)
            .Select(r => new MyAssetItem(r.a.Id, r.a.Tag, r.a.Name, r.a.Category!.Name, r.a.Location != null ? r.a.Location.Name : null, r.x.AssignedAt, r.x.DueDate, r.x.ConditionOut.ToString(), r.a.WarrantyUntil, r.x.Id, r.x.ReceiptNo, r.x.AcknowledgedAt,
                r.a.MeterUnit.ToString(), r.a.MeterValue))
            .ToListAsync(ct);
        if (rows.Count == 0) return rows;
        var ids = rows.Select(r => r.Id).ToList();
        var next = (await db.AssetRenewals.AsNoTracking().Where(r => ids.Contains(r.AssetId) && r.RemovedAt == null).Select(r => new { r.AssetId, r.Kind, r.Title, r.ExpiresOn }).ToListAsync(ct))
            .GroupBy(r => r.AssetId).ToDictionary(g => g.Key, g => g.MinBy(r => r.ExpiresOn)!);
        return [.. rows.Select(r => next.TryGetValue(r.Id, out var n) ? r with { NextRenewalKind = n.Kind.ToString(), NextRenewalTitle = n.Title, NextRenewalOn = n.ExpiresOn } : r)];
    }

    public async Task<List<StatusOption>> NextStatusesAsync(Guid assetId, CancellationToken ct = default)
    {
        var a = await db.Assets.AsNoTracking().Where(x => x.Id == assetId).Select(x => new { x.Status, x.HolderUserId, x.ArchivedAt }).FirstOrDefaultAsync(ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) return [];
        // Handing out is its own action, so "in use" is never a manual move; a held asset can only be reported lost or stolen (everything else needs a check-in first).
        return AssetLifecycle.Targets(a.Status).Where(s => s != AssetStatus.InUse && (a.HolderUserId is null || s is AssetStatus.Lost or AssetStatus.Stolen))
            .Select(s => new StatusOption(s.ToString(), AssetLifecycle.NeedsReason(s))).ToList();
    }

    // ───────── check out / in ─────────
    public async Task<AssignmentItem> CheckOutAsync(Guid assetId, CheckOutRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var note = Clean(req.Note, 500, "note", f);
        if (!TryCondition(req.Condition, AssetCondition.Good, out var cond)) f["condition"] = "Choose Good, Fair or Damaged.";
        if (req.HolderUserId is null) f["holderUserId"] = "Choose who receives it.";
        if (req.DueDate is { } due && due < DateOnly.FromDateTime(clock.UtcNow.UtcDateTime)) f["dueDate"] = "The return date can't be in the past.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets can't be handed out.");
        AssetMasterService.CheckVersion(a.Version, req.Version);
        if (a.HolderUserId is not null) throw DomainException.Conflict("This asset is already with someone. Check it in first.");
        if (!AssetLifecycle.IsHoldable(a.Status)) throw DomainException.Invariant($"An asset that is {Label(a.Status)} can't be handed out.");
        var holder = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == req.HolderUserId, ct);
        if (holder is null || holder.Status != UserStatus.Active) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["holderUserId"] = "Choose an active person." });

        return await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow; var from = a.Status;
            var x = new AssetAssignment { AssetId = a.Id, HolderUserId = holder.Id, AssignedAt = now, AssignedBy = actor.UserId, ConditionOut = cond, NoteOut = note, DueDate = req.DueDate, ReceiptNo = await NextReceiptNoAsync(ct) };
            db.AssetAssignments.Add(x);
            a.HolderUserId = holder.Id; a.Status = AssetStatus.InUse; a.Version++; a.UpdatedAt = now; a.UpdatedBy = actor.UserId;
            db.AssetEvents.Add(Event(a.Id, actor, "checked_out", from.ToString(), a.Status.ToString(), null, new { holder = holder.Name, holderId = holder.Id, condition = cond.ToString(), due = req.DueDate }));
            audit.Record("asset.check_out", "asset", a.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["holder"] = holder.Email });
            await notify.HandedOutAsync(holder.Id, actor.UserId, a.Tag, a.Name, req.DueDate, ct);
            await SaveAsync(ct);
            return new AssignmentItem(x.Id, holder.Id, holder.Name, now, actor.Name, cond.ToString(), note, req.DueDate, null, null, null, null, x.ReceiptNo);
        }, ct);
    }

    public async Task CheckInAsync(Guid assetId, CheckInRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var note = Clean(req.Note, 500, "note", f);
        if (!TryCondition(req.Condition, AssetCondition.Good, out var cond)) f["condition"] = "Choose Good, Fair or Damaged.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        AssetMasterService.CheckVersion(a.Version, req.Version);
        var open = await db.AssetAssignments.FirstOrDefaultAsync(x => x.AssetId == assetId && x.ReturnedAt == null, ct);
        if (open is null || a.HolderUserId is null) throw DomainException.Conflict("Nobody holds this asset right now.");

        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow; var from = a.Status;
            open.ReturnedAt = now; open.ReturnedBy = actor.UserId; open.ConditionIn = cond; open.NoteIn = note;
            a.HolderUserId = null; a.Status = cond == AssetCondition.Damaged ? AssetStatus.InMaintenance : AssetStatus.InStock; a.Version++; a.UpdatedAt = now; a.UpdatedBy = actor.UserId;
            db.AssetEvents.Add(Event(a.Id, actor, "checked_in", from.ToString(), a.Status.ToString(), null, new { holderId = open.HolderUserId, condition = cond.ToString() }));
            audit.Record("asset.check_in", "asset", a.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["condition"] = cond.ToString() });
            await SaveAsync(ct);
            return 0;
        }, ct);
    }

    // ───────── transfer (PRD CUS-003) ─────────
    /// <summary>
    /// Passes a held asset straight to another person (and, if wanted, a new location or cost center) in one step: the first person's custody ends and the second's begins
    /// in the same transaction, so the asset is never "with nobody" in between. Each move gets its own handover receipt.
    /// </summary>
    public async Task<AssignmentItem> TransferAsync(Guid assetId, TransferRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var note = Clean(req.Note, 500, "note", f);
        if (!TryCondition(req.Condition, AssetCondition.Good, out var cond)) f["condition"] = "Choose Good, Fair or Damaged.";
        if (req.ToUserId is null) f["toUserId"] = "Choose who receives it.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets can't be transferred.");
        AssetMasterService.CheckVersion(a.Version, req.Version);
        var open = await db.AssetAssignments.FirstOrDefaultAsync(x => x.AssetId == assetId && x.ReturnedAt == null, ct);
        if (open is null || a.HolderUserId is null) throw DomainException.Conflict("Nobody holds this asset right now. Hand it out instead.");
        if (open.HolderUserId == req.ToUserId) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["toUserId"] = "This person already holds the asset." });
        var to = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == req.ToUserId, ct);
        if (to is null || to.Status != UserStatus.Active) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["toUserId"] = "Choose an active person." });
        if ((req.LocationId is not null || req.CostCenterId is not null) && !(await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsUpdate))
            throw DomainException.DeniedBecause("Changing the location or cost center needs permission to edit assets.");
        if (req.LocationId is { } loc && !await db.Locations.AnyAsync(l => l.Id == loc && l.ArchivedAt == null, ct)) f["locationId"] = "Choose an active location.";
        if (req.CostCenterId is { } cc && !await db.CostCenters.AnyAsync(c => c.Id == cc && c.ArchivedAt == null, ct)) f["costCenterId"] = "Choose an active cost center.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var fromName = await db.Users.AsNoTracking().Where(u => u.Id == open.HolderUserId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "—";

        return await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow;
            open.ReturnedAt = now; open.ReturnedBy = actor.UserId; open.ConditionIn = cond; open.NoteIn = $"Transferred to {to.Name}" + (note is null ? "" : $": {note}");
            await SaveAsync(ct); // the old custody must be closed before the new one opens (one holder per asset is a database rule)
            var x = new AssetAssignment { AssetId = a.Id, HolderUserId = to.Id, AssignedAt = now, AssignedBy = actor.UserId, ConditionOut = cond, NoteOut = note, ReceiptNo = await NextReceiptNoAsync(ct), TransferredFromUserId = open.HolderUserId };
            db.AssetAssignments.Add(x);
            a.HolderUserId = to.Id; a.Version++; a.UpdatedAt = now; a.UpdatedBy = actor.UserId;
            if (req.LocationId is { } l2) a.LocationId = l2;
            if (req.CostCenterId is { } c2) a.CostCenterId = c2;
            db.AssetEvents.Add(Event(a.Id, actor, "transferred", a.Status.ToString(), a.Status.ToString(), note, new { from = fromName, fromId = open.HolderUserId, to = to.Name, toId = to.Id, condition = cond.ToString(), receipt = x.ReceiptNo }));
            audit.Record("asset.transfer", "asset", a.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["to"] = to.Email, ["receipt"] = x.ReceiptNo ?? "" });
            await notify.HandedOutAsync(to.Id, actor.UserId, a.Tag, a.Name, null, ct);
            await SaveAsync(ct);
            return new AssignmentItem(x.Id, to.Id, to.Name, now, actor.Name, cond.ToString(), note, null, null, null, null, null, x.ReceiptNo, null, fromName);
        }, ct);
    }

    // ───────── handover receipt (PRD CUS-005) ─────────
    /// <summary>The receipt for one hand-over. Readable by whoever received the asset and by anyone who can see the register.</summary>
    public async Task<HandoverReceipt> ReceiptAsync(Guid assignmentId, SessionPrincipal actor, CancellationToken ct = default)
    {
        var x = await db.AssetAssignments.AsNoTracking().FirstOrDefaultAsync(r => r.Id == assignmentId, ct) ?? throw DomainException.NotFound("Receipt");
        var mine = x.HolderUserId == actor.UserId;
        if (!mine && !(await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsRead)) throw DomainException.NotFound("Receipt");
        var a = await db.Assets.AsNoTracking().Where(s => s.Id == x.AssetId)
            .Select(s => new { s.Tag, s.Name, s.SerialNo, Cat = s.Category!.Name, Loc = s.Location != null ? s.Location.Name : null, ModelName = db.AssetModels.Where(m => m.Id == s.ModelId).Select(m => m.Brand + " " + m.Name).FirstOrDefault() })
            .FirstAsync(ct);
        var ids = new[] { x.HolderUserId, x.AssignedBy ?? Guid.Empty, x.TransferredFromUserId ?? Guid.Empty }.Where(i => i != Guid.Empty).Distinct().ToList();
        var people = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Name, Dept = u.Profile != null ? u.Profile.Department : null }).ToDictionaryAsync(u => u.Id, ct);
        string? N(Guid? id) => id is { } g && people.TryGetValue(g, out var p) ? p.Name : null;
        people.TryGetValue(x.HolderUserId, out var holder);
        return new HandoverReceipt(x.Id, x.ReceiptNo, x.TransferredFromUserId is null ? "Handover" : "Transfer", a.Tag, a.Name, a.SerialNo, a.Cat, a.ModelName, a.Loc, holder?.Name ?? "—", holder?.Dept,
            N(x.TransferredFromUserId), N(x.AssignedBy), x.AssignedAt, x.ConditionOut.ToString(), x.NoteOut, x.DueDate, x.AcknowledgedAt, x.ReturnedAt, mine && x.AcknowledgedAt is null && x.ReturnedAt is null);
    }

    /// <summary>The person who received the asset confirms they have it. Only they can do this, once, while they still hold it.</summary>
    public async Task AcknowledgeAsync(Guid assignmentId, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var x = await db.AssetAssignments.FirstOrDefaultAsync(r => r.Id == assignmentId && r.HolderUserId == actor.UserId, ct) ?? throw DomainException.NotFound("Receipt");
        if (x.AcknowledgedAt is not null) return;
        if (x.ReturnedAt is not null) throw DomainException.Invariant("You no longer hold this asset.");
        var tag = await db.Assets.AsNoTracking().Where(s => s.Id == x.AssetId).Select(s => s.Tag).FirstAsync(ct);
        var now = clock.UtcNow;
        // claim it in one statement so two simultaneous confirmations produce one event
        if (await db.AssetAssignments.Where(r => r.Id == assignmentId && r.AcknowledgedAt == null).ExecuteUpdateAsync(u => u.SetProperty(r => r.AcknowledgedAt, now), ct) == 0) return;
        db.AssetEvents.Add(Event(x.AssetId, actor, "receipt_confirmed", null, null, null, new { receipt = x.ReceiptNo }));
        audit.Record("asset.receipt_confirm", "asset", x.AssetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = tag, ["receipt"] = x.ReceiptNo ?? "" });
        await SaveAsync(ct);
    }

    private async Task<string> NextReceiptNoAsync(CancellationToken ct)
    {
        var year = clock.UtcNow.Year; var tid = tenant.TenantId; const string key = "@BA";
        await db.ExecuteSqlAsync($"INSERT INTO asset_tag_counters (tenant_id, prefix, year, last) VALUES ({tid}, {key}, {year}, 0) ON CONFLICT DO NOTHING", ct);
        await db.ExecuteSqlAsync($"UPDATE asset_tag_counters SET last = last + 1 WHERE tenant_id = {tid} AND prefix = {key} AND year = {year}", ct);
        var last = await db.AssetTagCounters.AsNoTracking().Where(c => c.Prefix == key && c.Year == year).Select(c => c.Last).SingleAsync(ct);
        return $"BA-{year}-{last:D6}";
    }

    // ───────── other status moves ─────────
    public async Task TransitionAsync(Guid assetId, TransitionRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var reason = Clean(req.Reason, 500, "reason", f);
        if (!Enum.TryParse<AssetStatus>(req.To, true, out var to)) f["to"] = "Choose a valid status.";
        else if (AssetLifecycle.NeedsReason(to) && (reason is null || reason.Length < 3)) f["reason"] = "Say why (3–500 characters).";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets can't change status. Restore it first.");
        AssetMasterService.CheckVersion(a.Version, req.Version);
        if (!AssetLifecycle.CanMove(a.Status, to)) throw DomainException.Invariant($"An asset that is {Label(a.Status)} can't become {Label(to)}.");
        if (to == AssetStatus.InUse) throw DomainException.Invariant("Hand the asset to someone to put it in use.");
        var held = a.HolderUserId is not null;
        if (held && to is not (AssetStatus.Lost or AssetStatus.Stolen)) throw DomainException.Invariant("Check the asset in before changing its status.");

        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow; var from = a.Status;
            if (held)
            {
                // losing a held asset ends the person's custody so it can't stay "with" them forever
                var open = await db.AssetAssignments.FirstAsync(x => x.AssetId == assetId && x.ReturnedAt == null, ct);
                open.ReturnedAt = now; open.ReturnedBy = actor.UserId; open.NoteIn = $"Reported {Label(to)}: {reason}";
                a.HolderUserId = null;
            }
            a.Status = to; a.Version++; a.UpdatedAt = now; a.UpdatedBy = actor.UserId;
            db.AssetEvents.Add(Event(a.Id, actor, "status_changed", from.ToString(), to.ToString(), reason, null));
            audit.Record("asset.status", "asset", a.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["from"] = from.ToString(), ["to"] = to.ToString() });
            await SaveAsync(ct);
            return 0;
        }, ct);
    }

    // ───────── helpers ─────────
    private async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        catch (DbUpdateException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); } // e.g. a second hand-out lost the race to the one-holder index
    }

    private static bool TryCondition(string? s, AssetCondition dflt, out AssetCondition c)
    {
        if (string.IsNullOrWhiteSpace(s)) { c = dflt; return true; }
        return Enum.TryParse(s, true, out c) && Enum.IsDefined(c);
    }

    private static string? Clean(string? s, int max, string field, Dictionary<string, string> errors)
    {
        var v = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v is { } x && x.Length > max) errors[field] = $"Use at most {max} characters.";
        return v;
    }

    private static string Label(AssetStatus s) => s switch
    {
        AssetStatus.InStock => "in stock", AssetStatus.InUse => "in use", AssetStatus.InMaintenance => "in maintenance", AssetStatus.PendingDisposal => "pending disposal",
        AssetStatus.WrittenOff => "written off", _ => s.ToString().ToLowerInvariant(),
    };

    private AssetEvent Event(Guid assetId, SessionPrincipal actor, string type, string? from, string? to, string? reason, object? meta)
        => new() { AssetId = assetId, Ts = clock.UtcNow, ActorId = actor.UserId, ActorLabel = actor.Email, Type = type, FromStatus = from, ToStatus = to, Reason = reason, MetaJson = meta is null ? null : JsonSerializer.Serialize(meta, Json) };
}
