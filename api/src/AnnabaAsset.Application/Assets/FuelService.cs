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

public sealed record AddFuel(DateOnly? FilledOn, decimal? Litres, decimal? Amount, string? Currency, decimal? OdometerKm, string? Station, string? Note);
public sealed record VoidFuel(string? Reason);

/// <summary>
/// One fill. <c>Amount</c> is left out of the JSON for people without <c>assets.view_cost</c>, like every other cost. <c>KmSinceLast</c> and <c>KmPerLitre</c>
/// compare with the fill before it on the same vehicle (a full tank each time: the litres put in replace what the km since the last fill used).
/// </summary>
public sealed record FuelItem(Guid Id, Guid AssetId, string AssetTag, string AssetName, DateOnly FilledOn, decimal Litres,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Amount, string Currency, decimal OdometerKm, string? Station, string? Note,
    bool HasReceipt, decimal? KmSinceLast, decimal? KmPerLitre, string? ByName, DateTimeOffset CreatedAt, bool Voided, string? VoidReason);
/// <summary>A vehicle's fuel log. <c>KmPerLitre</c>: over all the fills shown (distance between the first and last fill, over the litres after the first).</summary>
public sealed record FuelLog(Guid AssetId, List<FuelItem> Entries, decimal TotalLitres, decimal? KmDriven, decimal? KmPerLitre,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CostItem>? Totals, bool CanAdd, bool CanVoid, bool CanSeeCost);

/// <summary>
/// Fuel (BBM) log per vehicle (docs/asset-management/09-feature-notes.md, "BBM"). Logged by whoever holds the vehicle (the driver, from My Assets),
/// or the people who manage assets, hand them out or maintain them (GA logging a pool car's fill from the receipt). Entries are never edited: a wrong one is voided with a reason.
/// The odometer at each fill must fit between the fills before and after it. A fill logged today above the current odometer is also recorded as a meter reading,
/// so km-based services keep counting. A receipt photo or PDF can be added to the entry; it is kept with the asset as a Receipt.
/// </summary>
public sealed class FuelService(IAppDb db, IClock clock, AuditWriter audit, AuthorizationService authz, AttachmentService files, AssetMeterService meter, MaintenanceService maintenance)
{
    private DateOnly Today() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    /// <summary>May this person log fuel for the vehicle now? (Also lets them see its log.)</summary>
    public async Task<bool> MayAddAsync(Asset a, SessionPrincipal actor, IReadOnlySet<string>? perms = null, CancellationToken ct = default)
    {
        if (a.ArchivedAt is not null || a.MeterUnit != MeterUnit.Km) return false;
        if (a.HolderUserId == actor.UserId) return true;
        perms ??= await authz.GetEffectivePermissionsAsync(actor.UserId, ct);
        return perms.Contains(Permissions.AssetsUpdate) || perms.Contains(Permissions.AssetsAssign) || perms.Contains(Permissions.MaintenanceExecute) || perms.Contains(Permissions.MaintenanceManage);
    }

    public async Task<FuelLog> LogAsync(Guid assetId, SessionPrincipal actor, CancellationToken ct = default)
    {
        var a = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Vehicle");
        var perms = await authz.GetEffectivePermissionsAsync(actor.UserId, ct);
        var canAdd = await MayAddAsync(a, actor, perms, ct);
        if (!perms.Contains(Permissions.AssetsRead) && !canAdd) throw DomainException.NotFound("Vehicle");
        var canCost = perms.Contains(Permissions.AssetsViewCost);
        var rows = await ItemsAsync(db.FuelEntries.AsNoTracking().Where(f => f.AssetId == assetId), canCost, 200, ct);
        var live = rows.Where(r => !r.Voided).ToList();
        var (driven, kpl) = Efficiency(live.Select(r => (r.OdometerKm, r.Litres)).ToList());
        var totals = canCost ? live.GroupBy(r => r.Currency).Select(g => new CostItem(g.Key, g.Sum(r => r.Amount ?? 0))).OrderBy(c => c.Currency).ToList() : null;
        return new FuelLog(assetId, rows, live.Sum(r => r.Litres), driven, kpl, totals, canAdd, perms.Contains(Permissions.AssetsUpdate), canCost);
    }

    /// <summary>Every fill across the vehicles, newest first, for the people who read the register.</summary>
    public async Task<PagedResult<FuelItem>> SearchAsync(Guid? assetId, DateOnly? from, DateOnly? to, int page, int pageSize, SessionPrincipal actor, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var q = db.FuelEntries.AsNoTracking().Where(f => f.VoidedAt == null);
        if (assetId is { } id) q = q.Where(f => f.AssetId == id);
        if (from is { } a) q = q.Where(f => f.FilledOn >= a);
        if (to is { } b) q = q.Where(f => f.FilledOn <= b);
        var total = await q.CountAsync(ct);
        var canCost = (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsViewCost);
        var ids = await q.OrderByDescending(f => f.FilledOn).ThenByDescending(f => f.OdometerKm).Skip((page - 1) * pageSize).Take(pageSize).Select(f => f.Id).ToListAsync(ct);
        var rows = await ItemsAsync(db.FuelEntries.AsNoTracking().Where(f => ids.Contains(f.Id)), canCost, pageSize, ct, withPrevious: true);
        return new PagedResult<FuelItem>(rows, page, pageSize, total);
    }

    public async Task<FuelItem> AddAsync(Guid assetId, AddFuel req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var today = Today();
        var f = new Dictionary<string, string>();
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var station = Clean(req.Station); var note = Clean(req.Note);
        if (req.FilledOn is null) f["filledOn"] = "Choose the date of the fill.";
        else if (req.FilledOn > today.AddDays(1)) f["filledOn"] = "The date can't be in the future.";
        else if (req.FilledOn < today.AddYears(-1)) f["filledOn"] = "That date is too far in the past.";
        if (req.Litres is null or <= 0 or > 2000) f["litres"] = "Enter the litres: more than 0, at most 2,000.";
        else if (decimal.Round(req.Litres.Value, 2) != req.Litres.Value) f["litres"] = "Use at most two decimal places.";
        if (req.Amount is null or < 0 or > 9_999_999_999m) f["amount"] = "Enter what it cost (zero or more).";
        var cur = (req.Currency ?? "IDR").Trim().ToUpperInvariant();
        if (cur.Length != 3 || !cur.All(char.IsAsciiLetterUpper)) f["currency"] = "Use a 3-letter currency code.";
        if (req.OdometerKm is null or < 0 or > AssetMeterService.MaxValue) f["odometerKm"] = "Enter the odometer (km) at the pump.";
        else if (decimal.Round(req.OdometerKm.Value, 1) != req.OdometerKm.Value) f["odometerKm"] = "Use at most one decimal place.";
        if (station is { Length: > 120 }) f["station"] = "Use at most 120 characters.";
        if (note is { Length: > 500 }) f["note"] = "Use at most 500 characters.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        var km = req.OdometerKm!.Value; var on = req.FilledOn!.Value;
        FuelEntry entry = null!; var read = false;
        await db.InTransactionAsync(async () =>
        {
            // one fill at a time per vehicle, so the odometer order is judged against the log as it is now
            await db.ExecuteSqlAsync($"SELECT id FROM assets WHERE id = {assetId} FOR UPDATE", ct);
            var a = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Vehicle");
            if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets don't take fuel entries. Restore it first.");
            if (a.MeterUnit != MeterUnit.Km) throw DomainException.Invariant("Fuel is logged for vehicles with an odometer. Record a km reading on the asset first.");
            if (!await MayAddAsync(a, actor, null, ct)) throw DomainException.DeniedBecause("Only the person holding this vehicle, or someone who manages vehicles, can log its fuel.");

            var live = db.FuelEntries.Where(x => x.AssetId == assetId && x.VoidedAt == null);
            var before = await live.Where(x => x.FilledOn <= on).OrderByDescending(x => x.OdometerKm).Select(x => new { x.OdometerKm, x.FilledOn }).FirstOrDefaultAsync(ct);
            var after = await live.Where(x => x.FilledOn > on).OrderBy(x => x.OdometerKm).Select(x => new { x.OdometerKm, x.FilledOn }).FirstOrDefaultAsync(ct);
            if (before is not null && km < before.OdometerKm)
                throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["odometerKm"] = $"A fill on {before.FilledOn:yyyy-MM-dd} was already at {AssetMeterService.Show(before.OdometerKm)} km. The odometer can't go back." });
            if (after is not null && km > after.OdometerKm)
                throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["odometerKm"] = $"A later fill ({after.FilledOn:yyyy-MM-dd}) was at {AssetMeterService.Show(after.OdometerKm)} km, less than this." });

            var now = clock.UtcNow;
            entry = new FuelEntry { AssetId = assetId, FilledOn = on, Litres = req.Litres!.Value, Amount = req.Amount!.Value, Currency = cur, OdometerKm = km, Station = station, Note = note, CreatedAt = now, CreatedBy = actor.UserId };
            db.FuelEntries.Add(entry);
            db.AssetEvents.Add(new AssetEvent { AssetId = assetId, Ts = now, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "fuel_added", Reason = $"{Litres(entry.Litres)} L · {AssetMeterService.Show(km)} km · {on:yyyy-MM-dd}{(station is null ? "" : $" · {station}")}" });
            audit.Record("asset.fuel_add", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email,
                new Dictionary<string, string> { ["tag"] = a.Tag, ["litres"] = Litres(entry.Litres), ["km"] = AssetMeterService.Show(km), ["filledOn"] = on.ToString("yyyy-MM-dd") });
            await db.SaveChangesAsync(ct);
            // a fill logged today past the odometer is a reading too, so km-based services keep counting
            if (on >= today && (a.MeterValue is null || km > a.MeterValue))
            {
                await meter.RecordCoreAsync(assetId, new RecordReading(km, "Km", null, $"Fuel fill{(station is null ? "" : $" · {station}")}", false), actor, client, checkAccess: false, ct);
                read = true;
            }
            return 0;
        }, ct);
        if (read) await maintenance.GenerateDueAsync(false, ct, assetId);
        return await OneAsync(entry.Id, actor, ct);
    }

    public async Task<FuelItem> AttachReceiptAsync(Guid id, string? name, byte[] bytes, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var e = await db.FuelEntries.Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Fuel entry");
        var perms = await authz.GetEffectivePermissionsAsync(actor.UserId, ct);
        if (e.CreatedBy != actor.UserId && !perms.Contains(Permissions.AssetsUpdate)) throw DomainException.DeniedBecause("Only the person who logged this fill, or someone who manages assets, can add its receipt.");
        if (e.VoidedAt is not null) throw DomainException.Invariant("This entry was voided.");
        if (e.ReceiptAttachmentId is not null) throw DomainException.Conflict("This fill already has a receipt.");
        var file = files.AddReceipt(e.AssetId, name, bytes, actor);
        e.ReceiptAttachmentId = file.Id;
        audit.Record("asset.fuel_receipt", "asset", e.AssetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = e.Asset!.Tag, ["file"] = file.FileName, ["size"] = bytes.Length.ToString() });
        await db.SaveChangesAsync(ct);
        return await OneAsync(id, actor, ct);
    }

    /// <summary>The receipt, for anyone who may see the vehicle's fuel log.</summary>
    public async Task<AttachmentFile> ReceiptAsync(Guid id, SessionPrincipal actor, CancellationToken ct = default)
    {
        var e = await db.FuelEntries.AsNoTracking().Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Fuel entry");
        var perms = await authz.GetEffectivePermissionsAsync(actor.UserId, ct);
        if (e.ReceiptAttachmentId is null || (!perms.Contains(Permissions.AssetsRead) && e.CreatedBy != actor.UserId && !await MayAddAsync(e.Asset!, actor, perms, ct))) throw DomainException.NotFound("Receipt");
        return await files.GetAsync(e.ReceiptAttachmentId.Value, ct);
    }

    public async Task VoidAsync(Guid id, VoidFuel req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var reason = (req.Reason ?? "").Trim();
        if (reason.Length is < 3 or > 500) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["reason"] = "Say why (3–500 characters)." });
        var e = await db.FuelEntries.Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Fuel entry");
        if (e.VoidedAt is not null) return;
        var now = clock.UtcNow;
        e.VoidedAt = now; e.VoidedBy = actor.UserId; e.VoidReason = reason;
        db.AssetEvents.Add(new AssetEvent { AssetId = e.AssetId, Ts = now, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "fuel_voided", Reason = $"{Litres(e.Litres)} L · {e.FilledOn:yyyy-MM-dd} · {reason}" });
        audit.Record("asset.fuel_void", "asset", e.AssetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = e.Asset!.Tag, ["reason"] = reason });
        await db.SaveChangesAsync(ct);
    }

    // ───────── helpers ─────────

    /// <summary>Full-to-full: the distance between the lowest and highest odometer, over the litres of every fill after the lowest. Null with fewer than two fills.</summary>
    internal static (decimal? Driven, decimal? KmPerLitre) Efficiency(IReadOnlyList<(decimal Km, decimal Litres)> fills)
    {
        if (fills.Count < 2) return (null, null);
        var ordered = fills.OrderBy(x => x.Km).ToList();
        var driven = ordered[^1].Km - ordered[0].Km;
        var litres = ordered.Skip(1).Sum(x => x.Litres);
        return (driven, litres > 0 && driven > 0 ? decimal.Round(driven / litres, 2) : null);
    }

    internal static string Litres(decimal l) => l.ToString(l == decimal.Truncate(l) ? "#,0" : "#,0.##", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<FuelItem> OneAsync(Guid id, SessionPrincipal actor, CancellationToken ct)
    {
        var canCost = (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsViewCost);
        return (await ItemsAsync(db.FuelEntries.AsNoTracking().Where(f => f.Id == id), canCost, 1, ct, withPrevious: true)).Single();
    }

    /// <summary>Newest first. Km since the last fill comes from the previous live fill of the same vehicle (looked up when only some rows are loaded).</summary>
    private async Task<List<FuelItem>> ItemsAsync(IQueryable<FuelEntry> q, bool canCost, int take, CancellationToken ct, bool withPrevious = false)
    {
        var rows = await q.OrderByDescending(f => f.FilledOn).ThenByDescending(f => f.OdometerKm).Take(take)
            .Select(f => new { f, Tag = f.Asset!.Tag, Name = f.Asset.Name }).ToListAsync(ct);
        var ids = rows.Where(r => r.f.CreatedBy != null).Select(r => r.f.CreatedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var result = new List<FuelItem>();
        foreach (var r in rows)
        {
            var e = r.f; decimal? prev = null;
            if (e.VoidedAt is null)
            {
                prev = rows.Where(o => o.f.AssetId == e.AssetId && o.f.VoidedAt == null && o.f.Id != e.Id && o.f.OdometerKm < e.OdometerKm).Select(o => (decimal?)o.f.OdometerKm).Max();
                if (withPrevious || prev is null)
                {
                    var p = await db.FuelEntries.AsNoTracking().Where(o => o.AssetId == e.AssetId && o.VoidedAt == null && o.Id != e.Id && o.OdometerKm < e.OdometerKm).MaxAsync(o => (decimal?)o.OdometerKm, ct);
                    if (p is not null && (prev is null || p > prev)) prev = p;
                }
            }
            var since = prev is { } pv ? e.OdometerKm - pv : (decimal?)null;
            result.Add(new FuelItem(e.Id, e.AssetId, r.Tag, r.Name, e.FilledOn, e.Litres, canCost ? e.Amount : null, e.Currency, e.OdometerKm, e.Station, e.Note, e.ReceiptAttachmentId is not null,
                since, since is > 0 ? decimal.Round(since.Value / e.Litres, 2) : null, e.CreatedBy is { } u && names.TryGetValue(u, out var n) ? n : null, e.CreatedAt, e.VoidedAt is not null, e.VoidReason));
        }
        return result;
    }
}
