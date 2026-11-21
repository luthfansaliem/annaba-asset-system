using System.Globalization;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

public sealed record RecordReading(decimal? Value, string? Unit, DateTimeOffset? ReadAt, string? Note, bool? MeterReplaced);
public sealed record MeterReadingItem(Guid Id, decimal Value, string Unit, DateTimeOffset ReadAt, bool MeterReplaced, string? Note, string? ByName);
public sealed record MeterView(string Unit, decimal? Value, DateTimeOffset? ReadAt, bool CanRecord, List<MeterReadingItem> Readings);
public sealed record ReadingRecorded(MeterView Meter, int WorkOrdersCreated);

/// <summary>
/// Odometer (km) and hour-meter readings (docs/asset-management/09-feature-notes.md, "Kendaraan"). The first reading fixes the unit; after that readings only go up,
/// unless the person says the meter was replaced. A reading can raise preventive work straight away when a schedule counts in km or hours.
/// Whoever holds the asset may record readings (a driver logs the odometer), as may people who edit assets or do maintenance.
/// </summary>
public sealed class AssetMeterService(IAppDb db, IClock clock, AuditWriter audit, AuthorizationService authz, MaintenanceService maintenance)
{
    public const decimal MaxValue = 99_999_999m;

    public async Task<MeterView> GetAsync(Guid assetId, SessionPrincipal actor, CancellationToken ct = default)
    {
        var a = await db.Assets.AsNoTracking().Where(x => x.Id == assetId).Select(x => new { x.MeterUnit, x.MeterValue, x.MeterReadAt, x.HolderUserId, x.ArchivedAt }).FirstOrDefaultAsync(ct)
            ?? throw DomainException.NotFound("Asset");
        if (a.HolderUserId != actor.UserId && !(await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsRead)) throw DomainException.NotFound("Asset");
        var rows = await db.AssetMeterReadings.AsNoTracking().Where(r => r.AssetId == assetId).OrderByDescending(r => r.ReadAt).ThenByDescending(r => r.CreatedAt).Take(50).ToListAsync(ct);
        var ids = rows.Where(r => r.CreatedBy != null).Select(r => r.CreatedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var can = a.ArchivedAt is null && await MayRecordAsync(a.HolderUserId, actor, ct);
        return new MeterView(a.MeterUnit.ToString(), a.MeterValue, a.MeterReadAt, can,
            [.. rows.Select(r => new MeterReadingItem(r.Id, r.Value, r.Unit.ToString(), r.ReadAt, r.MeterReplaced, r.Note, r.CreatedBy is { } u && names.TryGetValue(u, out var n) ? n : null))]);
    }

    public async Task<ReadingRecorded> RecordAsync(Guid assetId, RecordReading req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        await RecordCoreAsync(assetId, req, actor, client, checkAccess: true, ct);
        // a reading that reaches a service raises the work order now rather than at the next scheduler run
        var created = await maintenance.GenerateDueAsync(false, ct, assetId);
        return new ReadingRecorded(await GetAsync(assetId, actor, ct), created);
    }

    /// <summary>
    /// Records one reading with every meter rule, inside the caller's transaction when there is one. Does not raise due work: call
    /// <see cref="MaintenanceService.GenerateDueAsync"/> after the commit. <paramref name="checkAccess"/> false is for callers that have already
    /// decided the person may record (a driver closing their booked trip).
    /// </summary>
    internal async Task RecordCoreAsync(Guid assetId, RecordReading req, SessionPrincipal actor, ClientInfo client, bool checkAccess, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var f = new Dictionary<string, string>();
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        var replaced = req.MeterReplaced ?? false;
        if (req.Value is null or < 0 or > MaxValue) f["value"] = "Enter the reading: a number from 0 to 99,999,999.";
        else if (decimal.Round(req.Value.Value, 1) != req.Value.Value) f["value"] = "Use at most one decimal place.";
        if (note is { Length: > 500 }) f["note"] = "Use at most 500 characters.";
        if (replaced && (note is null || note.Length < 3)) f["note"] = "Say what happened to the meter (at least 3 characters).";
        var readAt = req.ReadAt ?? now;
        if (readAt > now.AddMinutes(5)) f["readAt"] = "A reading can't be in the future.";
        else if (readAt < now.AddYears(-1)) f["readAt"] = "That date is too far in the past.";
        MeterUnit? unit = null;
        if (!string.IsNullOrWhiteSpace(req.Unit))
        {
            if (Enum.TryParse<MeterUnit>(req.Unit, true, out var u) && u != MeterUnit.None) unit = u;
            else f["unit"] = "Use Km or Hours.";
        }
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        await db.InTransactionAsync(async () =>
        {
            // one reading at a time per asset, judged against the latest one as it is now
            await db.ExecuteSqlAsync($"SELECT id FROM assets WHERE id = {assetId} FOR UPDATE", ct);
            var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
            if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets don't take readings. Restore it first.");
            if (checkAccess && !await MayRecordAsync(a.HolderUserId, actor, ct)) throw DomainException.DeniedBecause("Only the person holding this asset, or someone who manages assets or maintenance, can record its meter.");
            if (a.MeterUnit == MeterUnit.None && unit is null)
                throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["unit"] = "Say what the meter counts: Km or Hours." });
            if (a.MeterUnit != MeterUnit.None && unit is { } given && given != a.MeterUnit)
                throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["unit"] = $"This asset's meter counts {Unit(a.MeterUnit)}." });
            var value = req.Value!.Value;
            if (a.MeterReadAt is { } last && readAt < last)
                throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["readAt"] = "This is older than the latest reading. Readings are entered in order." });
            if (a.MeterValue is { } prev && value < prev && !replaced)
                throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["value"] = $"The meter last showed {Show(prev)} {Unit(a.MeterUnit)}. A lower reading is only accepted when the meter was replaced." });

            var firstUnit = a.MeterUnit == MeterUnit.None;
            if (firstUnit) a.MeterUnit = unit!.Value;
            var before = a.MeterValue;
            if (replaced && before is { } old)
            {
                // a new meter starts again from its own reading: keep what was left until each service
                foreach (var s in await db.MaintenanceSchedules.Where(s => s.AssetId == a.Id && s.EveryMeter != null && s.NextDueMeter != null).ToListAsync(ct))
                {
                    s.NextDueMeter = value + Math.Max(0, s.NextDueMeter!.Value - old); s.Version++;
                }
            }
            a.MeterValue = value; a.MeterReadAt = readAt; a.UpdatedAt = now; a.UpdatedBy = actor.UserId; // not a register edit: the asset's version stays, so an open edit form isn't refused
            db.AssetMeterReadings.Add(new AssetMeterReading { AssetId = a.Id, Unit = a.MeterUnit, Value = value, ReadAt = readAt, MeterReplaced = replaced, Note = note, CreatedAt = now, CreatedBy = actor.UserId });
            db.AssetEvents.Add(new AssetEvent
            {
                AssetId = a.Id, Ts = now, ActorId = actor.UserId, ActorLabel = actor.Email, Type = replaced ? "meter_replaced" : "meter_read",
                Reason = $"{Show(value)} {Unit(a.MeterUnit)}{(note is null ? "" : $" · {note}")}",
            });
            audit.Record("asset.meter_reading", "asset", a.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email,
                new Dictionary<string, string> { ["tag"] = a.Tag, ["value"] = Show(value), ["unit"] = a.MeterUnit.ToString(), ["replaced"] = replaced ? "yes" : "no" });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    private async Task<bool> MayRecordAsync(Guid? holder, SessionPrincipal actor, CancellationToken ct)
    {
        if (holder == actor.UserId) return true;
        var perms = await authz.GetEffectivePermissionsAsync(actor.UserId, ct);
        return perms.Contains(Permissions.AssetsUpdate) || perms.Contains(Permissions.MaintenanceExecute) || perms.Contains(Permissions.MaintenanceManage);
    }

    public static string Unit(MeterUnit u) => u == MeterUnit.Hours ? "hours" : "km";
    public static string Show(decimal v) => v.ToString(v == decimal.Truncate(v) ? "#,0" : "#,0.0", CultureInfo.InvariantCulture);
}
