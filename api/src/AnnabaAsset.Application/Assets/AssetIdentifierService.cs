using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Assets;

public sealed record IdentifierItem(Guid Id, string Kind, string Value, string Status, DateTimeOffset CreatedAt, string? CreatedByName, DateTimeOffset? RetiredAt);
public sealed record PairTag(string? Epc);
public sealed record PairRow(string? Tag, string? Epc);
public sealed record PairImport(List<PairRow>? Rows, bool? DryRun);
public sealed record PairImportRow(int Line, string Tag, string Epc, string Result, string? Reason);
public sealed record PairImportResult(List<PairImportRow> Rows, int Ok, int Errors, bool Saved);

/// <summary>
/// RFID tags (PRD AD-05, docs/asset-management/14-rfid-design.md). A chip's code (its EPC) points at an asset next to the asset's own tag; reading it never changes the asset,
/// it only identifies it. An asset can have several over its life (a chip is replaced) but one is active at a time, and a code that was ever used is never given to another asset.
/// </summary>
public sealed partial class AssetIdentifierService(IAppDb db, IClock clock, AuditWriter audit)
{
    public const int MaxImportRows = 1000;

    [GeneratedRegex("^[0-9A-F]{8,64}$")] private static partial Regex Hex();

    /// <summary>The code as stored: no spaces, dashes, colons or 0x prefix, upper case, 8 to 64 hexadecimal digits in whole bytes. Null when it can't be a tag code.</summary>
    public static string? Normalize(string? raw)
    {
        var s = (raw ?? "").Trim().Replace(" ", "").Replace("-", "").Replace(":", "").ToUpperInvariant();
        if (s.StartsWith("0X", StringComparison.Ordinal)) s = s[2..];
        return s.Length % 2 == 0 && Hex().IsMatch(s) ? s : null;
    }

    private static DomainException BadCode(string? raw) => DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["epc"] = string.IsNullOrWhiteSpace(raw) ? "Read or type the tag's code." : "A tag code is 8 to 64 hexadecimal characters (0-9 and A-F), for example E2801160600002040E1C2A3B." });

    public async Task<List<IdentifierItem>> ListAsync(Guid assetId, CancellationToken ct = default)
    {
        if (!await db.Assets.AnyAsync(a => a.Id == assetId, ct)) throw DomainException.NotFound("Asset");
        var rows = await db.AssetIdentifiers.AsNoTracking().Where(i => i.AssetId == assetId).OrderBy(i => i.Status).ThenByDescending(i => i.CreatedAt).ToListAsync(ct);
        var ids = rows.Where(r => r.CreatedBy != null).Select(r => r.CreatedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return [.. rows.Select(r => new IdentifierItem(r.Id, r.Kind.ToString(), r.Value, r.Status.ToString(), r.CreatedAt, r.CreatedBy is { } u && names.TryGetValue(u, out var n) ? n : null, r.RetiredAt))];
    }

    /// <summary>Pairs a chip with an asset. A chip already active on another asset, or one that was retired, is refused. Pairing a new chip retires the asset's previous one.</summary>
    public async Task<List<IdentifierItem>> PairAsync(Guid assetId, string? epc, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var a = await db.Assets.AsNoTracking().Where(x => x.Id == assetId).Select(x => new { x.Id, x.Tag, x.ArchivedAt }).FirstOrDefaultAsync(ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets can't take a new tag. Restore it first.");
        var value = Normalize(epc) ?? throw BadCode(epc);
        if (await ApplyAsync(a.Id, a.Tag, value, actor, client, ct) is { } refusal) throw refusal;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw DomainException.Conflict("That tag was just paired by someone else. Read it again."); }
        return await ListAsync(assetId, ct);
    }

    /// <summary>Adds the pairing to the unit of work (the caller saves). Returns the reason it is refused, or null.</summary>
    private async Task<DomainException?> ApplyAsync(Guid assetId, string assetTag, string value, SessionPrincipal actor, ClientInfo client, CancellationToken ct)
    {
        var existing = await db.AssetIdentifiers.FirstOrDefaultAsync(i => i.Kind == IdentifierKind.RfidEpc && i.Value == value, ct);
        if (existing is not null)
        {
            if (existing.AssetId == assetId && existing.Status == IdentifierStatus.Active) return null; // already paired with this asset: nothing to do
            if (existing.Status == IdentifierStatus.Retired) return DomainException.Conflict("That tag was retired and can't be used again. Use a new one.");
            var other = await db.Assets.AsNoTracking().Where(x => x.Id == existing.AssetId).Select(x => x.Tag).FirstOrDefaultAsync(ct);
            return DomainException.Conflict($"That tag is already paired with {other ?? "another asset"}. Retire it there first.");
        }
        var now = clock.UtcNow;
        foreach (var old in await db.AssetIdentifiers.Where(i => i.AssetId == assetId && i.Kind == IdentifierKind.RfidEpc && i.Status == IdentifierStatus.Active).ToListAsync(ct))
        {
            old.Status = IdentifierStatus.Retired; old.RetiredAt = now; old.RetiredBy = actor.UserId;
            db.AssetEvents.Add(new AssetEvent { AssetId = assetId, Ts = now, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "tag_retired", Reason = old.Value });
        }
        db.AssetIdentifiers.Add(new AssetIdentifier { AssetId = assetId, Kind = IdentifierKind.RfidEpc, Value = value, Status = IdentifierStatus.Active, CreatedAt = now, CreatedBy = actor.UserId });
        db.AssetEvents.Add(new AssetEvent { AssetId = assetId, Ts = now, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "tag_paired", Reason = value });
        audit.Record("asset.tag_pair", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = assetTag, ["epc"] = value });
        return null;
    }

    public async Task RetireAsync(Guid assetId, Guid identifierId, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var i = await db.AssetIdentifiers.FirstOrDefaultAsync(x => x.Id == identifierId && x.AssetId == assetId, ct) ?? throw DomainException.NotFound("Tag");
        if (i.Status == IdentifierStatus.Retired) return;
        var tag = await db.Assets.AsNoTracking().Where(x => x.Id == assetId).Select(x => x.Tag).FirstAsync(ct); var now = clock.UtcNow;
        i.Status = IdentifierStatus.Retired; i.RetiredAt = now; i.RetiredBy = actor.UserId;
        db.AssetEvents.Add(new AssetEvent { AssetId = assetId, Ts = now, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "tag_retired", Reason = i.Value });
        audit.Record("asset.tag_retire", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = tag, ["epc"] = i.Value });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Pairs many chips at once from a list of (asset tag, chip code). With <c>DryRun</c> (the default) nothing is saved and every row says what would happen; a real run saves
    /// only when no row is wrong, so a file is never half applied.
    /// </summary>
    public async Task<PairImportResult> ImportAsync(PairImport req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var input = req.Rows ?? [];
        if (input.Count == 0) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["rows"] = "Add at least one row." });
        if (input.Count > MaxImportRows) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["rows"] = $"Use at most {MaxImportRows} rows at a time." });
        var dry = req.DryRun ?? true;
        var tags = input.Select(r => (r.Tag ?? "").Trim()).Where(t => t.Length > 0).Distinct().ToList();
        var assets = await db.Assets.AsNoTracking().Where(a => tags.Contains(a.Tag)).Select(a => new { a.Id, a.Tag, a.ArchivedAt }).ToDictionaryAsync(a => a.Tag, ct);
        var rows = new List<PairImportRow>(); var seenCodes = new HashSet<string>(); var seenAssets = new HashSet<string>(); var work = new List<(Guid Id, string Tag, string Value)>();
        var line = 0;
        foreach (var r in input)
        {
            line++; var tag = (r.Tag ?? "").Trim(); var value = Normalize(r.Epc);
            string? why = null;
            if (tag.Length == 0) why = "Missing asset tag.";
            else if (!assets.TryGetValue(tag, out var asset)) why = $"No asset has the tag {tag}.";
            else if (asset.ArchivedAt is not null) why = "The asset is archived.";
            else if (value is null) why = "A tag code is 8 to 64 hexadecimal characters (0-9 and A-F), for example E2801160600002040E1C2A3B.";
            else if (!seenCodes.Add(value)) why = "This code appears twice in the file.";
            else if (!seenAssets.Add(tag)) why = "This asset appears twice in the file.";
            else
            {
                var existing = await db.AssetIdentifiers.AsNoTracking().FirstOrDefaultAsync(i => i.Kind == IdentifierKind.RfidEpc && i.Value == value, ct);
                if (existing is not null && !(existing.AssetId == asset.Id && existing.Status == IdentifierStatus.Active))
                    why = existing.Status == IdentifierStatus.Retired ? "This code was retired and can't be used again." : "This code is already paired with another asset.";
                else work.Add((asset.Id, asset.Tag, value));
            }
            rows.Add(new PairImportRow(line, tag, r.Epc?.Trim() ?? "", why is null ? "ok" : "error", why));
        }
        var errors = rows.Count(x => x.Result == "error");
        if (dry || errors > 0) return new PairImportResult(rows, rows.Count - errors, errors, false);
        foreach (var w in work) if (await ApplyAsync(w.Id, w.Tag, w.Value, actor, client, ct) is { } refusal) throw refusal;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw DomainException.Conflict("One of these tags was just paired by someone else. Check the file again."); }
        return new PairImportResult(rows, rows.Count, 0, true);
    }
}
