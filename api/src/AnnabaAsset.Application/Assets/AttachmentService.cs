using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Application.Profile;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Assets;

public sealed record AttachmentItem(Guid Id, string Kind, string FileName, string ContentType, long Size, string? Description, bool IsPrimary, DateTimeOffset UploadedAt, string? UploadedByName);
public sealed record AttachmentFile(byte[] Bytes, string ContentType, string FileName, bool Inline, string ETag);

/// <summary>
/// PRD AST-006. Photos and documents for an asset. The bytes are checked, not trusted: the type comes from the file's own header (never the name or the declared type),
/// sizes and counts are capped, names are cleaned, and downloads are served as an exact type with nosniff and a locked-down policy.
/// </summary>
public sealed class AttachmentService(IAppDb db, IClock clock, AuditWriter audit)
{
    public const int PhotoMaxBytes = 5 * 1024 * 1024, DocumentMaxBytes = 10 * 1024 * 1024, MaxPerAsset = 30;
    private static readonly Dictionary<string, string> DocTypes = new() { ["pdf"] = "application/pdf", ["docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ["xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" };

    public async Task<List<AttachmentItem>> ListAsync(Guid assetId, CancellationToken ct = default)
    {
        if (!await db.Assets.AnyAsync(a => a.Id == assetId, ct)) throw DomainException.NotFound("Asset");
        var rows = await db.AssetAttachments.AsNoTracking().Where(a => a.AssetId == assetId && a.Kind != AttachmentKind.Receipt).OrderByDescending(a => a.IsPrimary).ThenBy(a => a.Kind).ThenByDescending(a => a.UploadedAt)
            .Select(a => new { a.Id, a.Kind, a.FileName, a.ContentType, a.Size, a.Description, a.IsPrimary, a.UploadedAt, a.UploadedBy }).ToListAsync(ct);
        var ids = rows.Where(r => r.UploadedBy != null).Select(r => r.UploadedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return rows.Select(r => new AttachmentItem(r.Id, r.Kind.ToString(), r.FileName, r.ContentType, r.Size, r.Description, r.IsPrimary, r.UploadedAt, r.UploadedBy is { } u && names.TryGetValue(u, out var n) ? n : null)).ToList();
    }

    public async Task<AttachmentItem> UploadAsync(Guid assetId, string? name, string? description, byte[] bytes, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var a = await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets can't take new files. Restore it first.");
        var f = new Dictionary<string, string>();
        var desc = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (desc is { Length: > 200 }) f["description"] = "Use at most 200 characters.";
        var clean = CleanName(name);
        if (clean is null) f["name"] = "Give the file a name with its extension, for example invoice.pdf.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (await db.AssetAttachments.CountAsync(x => x.AssetId == assetId && x.Kind != AttachmentKind.Receipt, ct) >= MaxPerAsset) throw DomainException.Conflict($"An asset can have at most {MaxPerAsset} files.");

        var (kind, type) = Classify(bytes, clean!);
        var item = new AssetAttachment { AssetId = assetId, Kind = kind, FileName = clean!, ContentType = type, Size = bytes.Length, Description = desc, Bytes = bytes, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), UploadedAt = clock.UtcNow, UploadedBy = actor.UserId };
        // the first photo becomes the cover
        item.IsPrimary = kind == AttachmentKind.Photo && !await db.AssetAttachments.AnyAsync(x => x.AssetId == assetId && x.IsPrimary, ct);
        db.AssetAttachments.Add(item);
        db.AssetEvents.Add(new AssetEvent { AssetId = assetId, Ts = clock.UtcNow, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "file_added", Reason = clean });
        audit.Record("asset.file_add", "asset", assetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["file"] = clean!, ["size"] = bytes.Length.ToString(), ["kind"] = kind.ToString() });
        await db.SaveChangesAsync(ct);
        return (await ListAsync(assetId, ct)).First(x => x.Id == item.Id);
    }

    public async Task<AttachmentFile> GetAsync(Guid id, CancellationToken ct = default)
    {
        var a = await db.AssetAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("File");
        return new AttachmentFile(a.Bytes, a.ContentType, a.FileName, a.Kind == AttachmentKind.Photo || (a.Kind == AttachmentKind.Receipt && a.ContentType.StartsWith("image/")), "\"" + a.Sha256[..16] + "\"");
    }

    /// <summary>
    /// A fuel receipt (photo or PDF), checked exactly like any other file. It is kept with the asset as a Receipt: not counted against the asset's file limit,
    /// not listed among its files, never the cover. The caller links it to its fuel entry and saves; the fuel entry decides who may add and see it.
    /// </summary>
    public AssetAttachment AddReceipt(Guid assetId, string? name, byte[] bytes, SessionPrincipal actor)
    {
        var clean = CleanName(name) ?? throw Bad("Give the file a name with its extension, for example receipt.jpg.");
        var (kind, type) = Classify(bytes, clean);
        if (kind == AttachmentKind.Document && type != "application/pdf") throw Bad("Use a photo (PNG, JPEG, WebP) or a PDF of the receipt.");
        var item = new AssetAttachment { AssetId = assetId, Kind = AttachmentKind.Receipt, FileName = clean, ContentType = type, Size = bytes.Length, Description = "Fuel receipt", Bytes = bytes, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), UploadedAt = clock.UtcNow, UploadedBy = actor.UserId };
        db.AssetAttachments.Add(item);
        return item;
    }

    public async Task SetPrimaryAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var a = await db.AssetAttachments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("File");
        if (a.Kind != AttachmentKind.Photo) throw DomainException.Invariant("Only a photo can be the cover.");
        foreach (var other in await db.AssetAttachments.Where(x => x.AssetId == a.AssetId && x.IsPrimary && x.Id != id).ToListAsync(ct)) other.IsPrimary = false;
        a.IsPrimary = true;
        audit.Record("asset.file_cover", "asset", a.AssetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["file"] = a.FileName });
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var a = await db.AssetAttachments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("File");
        if (a.Kind == AttachmentKind.Receipt) throw DomainException.Invariant("This is a fuel receipt. It stays with its fuel entry; void the entry if it was wrong.");
        db.AssetAttachments.Remove(a);
        if (a.IsPrimary)
        {
            var next = await db.AssetAttachments.Where(x => x.AssetId == a.AssetId && x.Id != id && x.Kind == AttachmentKind.Photo).OrderBy(x => x.UploadedAt).FirstOrDefaultAsync(ct);
            if (next is not null) next.IsPrimary = true;
        }
        db.AssetEvents.Add(new AssetEvent { AssetId = a.AssetId, Ts = clock.UtcNow, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "file_removed", Reason = a.FileName });
        audit.Record("asset.file_remove", "asset", a.AssetId.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["file"] = a.FileName });
        await db.SaveChangesAsync(ct);
    }

    // ───────── checks ─────────
    private static (AttachmentKind Kind, string Type) Classify(byte[] b, string name)
    {
        var ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        if (b.Length == 0) throw Bad("Choose a file to upload.");
        if (ext is "png" or "jpg" or "jpeg" or "webp")
        {
            var info = ImageInspector.InspectPhoto(b, PhotoMaxBytes); // the header decides the type; the extension only has to be an image extension
            return (AttachmentKind.Photo, info.ContentType);
        }
        if (!DocTypes.TryGetValue(ext, out var type)) throw Bad("Use a PNG, JPEG, WebP, PDF, DOCX or XLSX file.");
        if (b.Length > DocumentMaxBytes) throw Bad($"The file must be {DocumentMaxBytes / (1024 * 1024)} MB or smaller.");
        var ok = ext == "pdf" ? b.Length > 5 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F' && b[4] == '-' : b.Length > 4 && b[0] == 'P' && b[1] == 'K' && b[2] == 3 && b[3] == 4;
        if (!ok) throw Bad("The file's contents don't match its type.");
        return (AttachmentKind.Document, type);
    }

    private static DomainException Bad(string msg) => DomainException.Validation(msg, new Dictionary<string, string> { ["file"] = msg });

    /// <summary>Keeps only the file's own name: no folders, no control characters, bounded length, and it must have an extension.</summary>
    internal static string? CleanName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Replace('\\', '/'); s = s[(s.LastIndexOf('/') + 1)..];
        var sb = new StringBuilder();
        foreach (var c in s) if (!char.IsControl(c) && c is not ('<' or '>' or ':' or '"' or '|' or '?' or '*')) sb.Append(c);
        s = sb.ToString().Trim().TrimStart('.');
        if (s.Length is 0 or > 120 || !s.Contains('.') || s.EndsWith('.')) return null;
        return s;
    }
}
