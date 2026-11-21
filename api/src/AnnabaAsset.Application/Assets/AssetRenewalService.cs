using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Application.Users;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Assets;

public sealed record SaveRenewal(string? Kind, string? Title, string? Number, DateOnly? ExpiresOn, int? RemindDaysBefore, string? Notes, int? Version);
public sealed record RemoveRenewal(string? Reason);
/// <summary><c>State</c>: Expired, DueSoon (inside its reminder window) or Ok. <c>DaysLeft</c> is negative once it has expired.</summary>
public sealed record RenewalItem(Guid Id, Guid AssetId, string AssetTag, string AssetName, string Kind, string? Title, string? Number, DateOnly ExpiresOn, int RemindDaysBefore, string? Notes,
    string State, int DaysLeft, string? HolderName, string? LocationName, int Version, DateTimeOffset UpdatedAt);
public sealed record RenewalSummary(int Expired, int DueSoon, int Total);

/// <summary>
/// Documents and permits with an end date (docs/asset-management/09-feature-notes.md, "Kendaraan"): a vehicle's STNK, annual tax, KIR, insurance, or any permit.
/// Each one reminds the people who manage assets, and the person holding the asset, once per end date, a set number of days ahead.
/// Renewing moves the end date on and the old date stays on the asset's timeline. Removing keeps the row (hidden) for the record.
/// </summary>
public sealed class AssetRenewalService(IAppDb db, IClock clock, AuditWriter audit, ITenantContext tenant, AssetNotifier notify)
{
    private DateOnly Today() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    public async Task<List<RenewalItem>> ListAsync(Guid assetId, CancellationToken ct = default)
    {
        if (!await db.Assets.AnyAsync(a => a.Id == assetId, ct)) throw DomainException.NotFound("Asset");
        return await Project(db.AssetRenewals.AsNoTracking().Where(r => r.AssetId == assetId && r.RemovedAt == null).OrderBy(r => r.ExpiresOn), ct);
    }

    /// <summary>Across the register: <c>due</c> (expired or inside the reminder window, the default), <c>expired</c>, or <c>all</c>. Archived assets are left out.</summary>
    public async Task<PagedResult<RenewalItem>> SearchAsync(string? view, string? kind, string? q, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var today = Today();
        var query = db.AssetRenewals.AsNoTracking().Where(r => r.RemovedAt == null && r.Asset!.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(kind))
        {
            if (!Enum.TryParse<RenewalKind>(kind, true, out var k)) throw DomainException.Validation("Unknown kind.", new Dictionary<string, string> { ["kind"] = "Use Registration, RoadTax, Inspection, Insurance, Permit or Other." });
            query = query.Where(r => r.Kind == k);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToLowerInvariant();
            query = query.Where(r => r.Asset!.Tag.ToLower().Contains(t) || r.Asset.Name.ToLower().Contains(t) || (r.Number != null && r.Number.ToLower().Contains(t)) || (r.Title != null && r.Title.ToLower().Contains(t)));
        }
        query = (view ?? "due").ToLowerInvariant() switch
        {
            "due" => query.Where(r => r.ExpiresOn <= today.AddDays(r.RemindDaysBefore)),
            "expired" => query.Where(r => r.ExpiresOn < today),
            "all" => query,
            _ => throw DomainException.Validation("Unknown view.", new Dictionary<string, string> { ["view"] = "Use due, expired or all." }),
        };
        var total = await query.CountAsync(ct);
        var rows = await Project(query.OrderBy(r => r.ExpiresOn).ThenBy(r => r.Asset!.Tag).Skip((page - 1) * pageSize).Take(pageSize), ct);
        return new PagedResult<RenewalItem>(rows, page, pageSize, total);
    }

    public async Task<RenewalSummary> SummaryAsync(CancellationToken ct = default)
    {
        var today = Today();
        var live = db.AssetRenewals.AsNoTracking().Where(r => r.RemovedAt == null && r.Asset!.ArchivedAt == null);
        return new RenewalSummary(await live.CountAsync(r => r.ExpiresOn < today, ct), await live.CountAsync(r => r.ExpiresOn >= today && r.ExpiresOn <= today.AddDays(r.RemindDaysBefore), ct), await live.CountAsync(ct));
    }

    public async Task<RenewalItem> CreateAsync(Guid assetId, SaveRenewal req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var a = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets can't take new documents. Restore it first.");
        var v = Validate(req);
        if (await db.AssetRenewals.CountAsync(r => r.AssetId == assetId && r.RemovedAt == null, ct) >= 30) throw DomainException.Invariant("An asset can have at most 30 documents.");
        var now = clock.UtcNow;
        var r = new AssetRenewal { AssetId = assetId, Kind = v.Kind, Title = v.Title, Number = v.Number, ExpiresOn = v.ExpiresOn, RemindDaysBefore = v.Remind, Notes = v.Notes, CreatedAt = now, CreatedBy = actor.UserId, UpdatedAt = now, UpdatedBy = actor.UserId };
        db.AssetRenewals.Add(r);
        db.AssetEvents.Add(Event(assetId, actor, "document_added", $"{Label(r)} · {r.ExpiresOn:yyyy-MM-dd}"));
        audit.Record("asset.document_add", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["kind"] = r.Kind.ToString(), ["expiresOn"] = r.ExpiresOn.ToString("yyyy-MM-dd") });
        await db.SaveChangesAsync(ct);
        return (await ListAsync(assetId, ct)).First(x => x.Id == r.Id);
    }

    /// <summary>Edits a document. A later end date is a renewal: the timeline keeps the old date and a new reminder will go out for the new one.</summary>
    public async Task<RenewalItem> UpdateAsync(Guid assetId, Guid id, SaveRenewal req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var r = await db.AssetRenewals.Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == id && x.AssetId == assetId && x.RemovedAt == null, ct) ?? throw DomainException.NotFound("Document");
        if (r.Asset!.ArchivedAt is not null) throw DomainException.Invariant("The asset is archived. Restore it first.");
        AssetMasterService.CheckVersion(r.Version, req.Version);
        var v = Validate(req);
        var old = r.ExpiresOn; var now = clock.UtcNow;
        r.Kind = v.Kind; r.Title = v.Title; r.Number = v.Number; r.ExpiresOn = v.ExpiresOn; r.RemindDaysBefore = v.Remind; r.Notes = v.Notes; r.UpdatedAt = now; r.UpdatedBy = actor.UserId; r.Version++;
        var renewed = v.ExpiresOn > old;
        db.AssetEvents.Add(Event(assetId, actor, renewed ? "document_renewed" : "document_updated", renewed ? $"{Label(r)} · {old:yyyy-MM-dd} → {r.ExpiresOn:yyyy-MM-dd}" : $"{Label(r)} · {r.ExpiresOn:yyyy-MM-dd}"));
        audit.Record(renewed ? "asset.document_renew" : "asset.document_update", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email,
            new Dictionary<string, string> { ["tag"] = r.Asset.Tag, ["kind"] = r.Kind.ToString(), ["expiresOn"] = r.ExpiresOn.ToString("yyyy-MM-dd"), ["was"] = old.ToString("yyyy-MM-dd") });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        return (await ListAsync(assetId, ct)).First(x => x.Id == id);
    }

    public async Task RemoveAsync(Guid assetId, Guid id, RemoveRenewal req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var reason = (req.Reason ?? "").Trim();
        if (reason.Length is < 3 or > 500) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["reason"] = "Say why (3–500 characters)." });
        var r = await db.AssetRenewals.Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == id && x.AssetId == assetId, ct) ?? throw DomainException.NotFound("Document");
        if (r.RemovedAt is not null) return;
        var now = clock.UtcNow;
        r.RemovedAt = now; r.RemovedBy = actor.UserId; r.Version++;
        db.AssetEvents.Add(Event(assetId, actor, "document_removed", $"{Label(r)} · {reason}"));
        audit.Record("asset.document_remove", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = r.Asset!.Tag, ["kind"] = r.Kind.ToString(), ["reason"] = reason });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Sends the reminders that have come due: one list per organisation to the people who manage assets, and a note to whoever holds the asset.
    /// Each end date is reminded once (marked in the same transaction as the queued mail). Safe to run from several instances.
    /// </summary>
    public async Task<int> RemindDueAsync(bool allTenants, CancellationToken ct = default)
    {
        var today = Today(); var sent = 0;
        var query = db.AssetRenewals.AsNoTracking().AsQueryable();
        if (allTenants) query = query.IgnoreQueryFilters();
        var candidates = (await query.Where(r => r.RemovedAt == null && r.Asset!.ArchivedAt == null && r.ExpiresOn <= today.AddDays(365) && (r.RemindedFor == null || r.RemindedFor != r.ExpiresOn))
                .Select(r => new { r.Id, r.TenantId, r.ExpiresOn, r.RemindDaysBefore }).ToListAsync(ct))
            .Where(r => r.ExpiresOn.AddDays(-r.RemindDaysBefore) <= today).ToList();
        foreach (var group in candidates.GroupBy(c => c.TenantId))
        {
            if (!await db.Tenants.AsNoTracking().AnyAsync(t => t.Id == group.Key && t.Status == TenantStatus.Active, ct)) continue;
            using var _ = allTenants ? tenant.Switch(group.Key) : null;
            try
            {
                db.ResetTracking();
                var ids = group.Select(g => g.Id).ToList();
                var rows = await db.AssetRenewals.Include(r => r.Asset).Where(r => ids.Contains(r.Id) && r.RemovedAt == null && (r.RemindedFor == null || r.RemindedFor != r.ExpiresOn)).OrderBy(r => r.ExpiresOn).ToListAsync(ct);
                if (rows.Count == 0) continue;
                await db.InTransactionAsync(async () =>
                {
                    var lines = rows.Select(r => new RenewalReminder(r.Asset!.Tag, r.Asset.Name, r.Kind, r.Title, r.Number, r.ExpiresOn, r.Asset.Id, r.Asset.HolderUserId)).ToList();
                    await notify.RenewalsDueAsync(lines, today, ct);
                    foreach (var r in rows) { r.RemindedFor = r.ExpiresOn; r.Version++; }
                    await db.SaveChangesAsync(ct);
                    return 0;
                }, ct);
                sent += rows.Count;
            }
            catch (DbUpdateConcurrencyException) { db.ResetTracking(); } // another instance reminded them first, or someone renewed one meanwhile: the next run picks up what is left
        }
        return sent;
    }

    // ───────── helpers ─────────
    private sealed record Valid(RenewalKind Kind, string? Title, string? Number, DateOnly ExpiresOn, int Remind, string? Notes);

    private Valid Validate(SaveRenewal req)
    {
        var f = new Dictionary<string, string>();
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var title = Clean(req.Title); var number = Clean(req.Number); var notes = Clean(req.Notes);
        if (!Enum.TryParse<RenewalKind>(req.Kind, true, out var kind) || !Enum.IsDefined(kind)) f["kind"] = "Choose what kind of document it is.";
        else if (kind == RenewalKind.Other && (title is null || title.Length < 2)) f["title"] = "Name the document (at least 2 characters).";
        if (title is { Length: > 120 }) f["title"] = "Use at most 120 characters.";
        if (number is { Length: > 80 }) f["number"] = "Use at most 80 characters.";
        if (notes is { Length: > 1000 }) f["notes"] = "Use at most 1000 characters.";
        if (req.ExpiresOn is null) f["expiresOn"] = "Choose the date it expires.";
        else if (req.ExpiresOn < Today().AddYears(-5) || req.ExpiresOn > Today().AddYears(50)) f["expiresOn"] = "Choose a date within 5 years back and 50 years ahead.";
        var remind = req.RemindDaysBefore ?? 30;
        if (remind is < 0 or > 365) f["remindDaysBefore"] = "Use 0–365 days.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        return new Valid(kind, title, number, req.ExpiresOn!.Value, remind, notes);
    }

    private async Task<List<RenewalItem>> Project(IQueryable<AssetRenewal> q, CancellationToken ct)
    {
        var today = Today();
        var rows = await q.Select(r => new
        {
            r, Tag = r.Asset!.Tag, Name = r.Asset.Name, Holder = r.Asset.Holder != null ? r.Asset.Holder.Name : null, Loc = r.Asset.Location != null ? r.Asset.Location.Name : null,
        }).ToListAsync(ct);
        return [.. rows.Select(x =>
        {
            var left = x.r.ExpiresOn.DayNumber - today.DayNumber;
            var state = left < 0 ? "Expired" : left <= x.r.RemindDaysBefore ? "DueSoon" : "Ok";
            return new RenewalItem(x.r.Id, x.r.AssetId, x.Tag, x.Name, x.r.Kind.ToString(), x.r.Title, x.r.Number, x.r.ExpiresOn, x.r.RemindDaysBefore, x.r.Notes, state, left, x.Holder, x.Loc, x.r.Version, x.r.UpdatedAt);
        })];
    }

    /// <summary>English label for the timeline and audit trail; the screens and emails translate the kind themselves.</summary>
    public static string Label(RenewalKind kind, string? title) => title ?? kind switch
    {
        RenewalKind.Registration => "Vehicle registration (STNK)",
        RenewalKind.RoadTax => "Annual vehicle tax",
        RenewalKind.Inspection => "Roadworthiness test (KIR)",
        RenewalKind.Insurance => "Insurance",
        RenewalKind.Permit => "Permit",
        _ => "Document",
    };
    private static string Label(AssetRenewal r) => Label(r.Kind, r.Title) + (r.Number is null ? "" : $" {r.Number}");

    private AssetEvent Event(Guid assetId, SessionPrincipal actor, string type, string reason)
        => new() { AssetId = assetId, Ts = clock.UtcNow, ActorId = actor.UserId, ActorLabel = actor.Email, Type = type, Reason = reason };
}
