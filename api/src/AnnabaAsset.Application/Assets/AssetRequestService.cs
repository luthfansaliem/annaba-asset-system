using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Application.Users;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Assets;

public sealed record CreateAssetRequest(string? Kind, Guid? CategoryId, Guid? AssetId, string? Reason, DateOnly? NeededBy);
public sealed record DecideAssetRequest(string? Note);
public sealed record FulfilAssetRequest(Guid? AssetId, string? Note);
public sealed record RequestableCategory(Guid Id, string Name);
public sealed record AssetRequestItem(Guid Id, Guid RequesterId, string RequesterName, string RequesterEmail, string Kind, Guid? CategoryId, string? CategoryName, Guid? AssetId, string? AssetTag, string? AssetName,
    string Reason, DateOnly? NeededBy, string Status, DateTimeOffset CreatedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote, string? FulfilledAssetTag);

/// <summary>
/// PRD REQ-001…003, 005. Anyone signed in can ask for equipment or report a damaged or lost asset they hold; someone with <c>asset_requests.approve</c> decides (never their own).
/// Approving a report acts on the asset at once (damaged → taken back into maintenance, lost → marked lost); approving a request waits for a custodian to hand over a matching asset.
/// </summary>
public sealed class AssetRequestService(IAppDb db, IClock clock, AuditWriter audit, AssetCustodyService custody, AssetNotifier notify)
{
    public const int ReasonMin = 10, ReasonMax = 500;

    public async Task<List<RequestableCategory>> CategoriesAsync(CancellationToken ct = default)
        => await db.AssetCategories.AsNoTracking().Where(c => c.ArchivedAt == null).OrderBy(c => c.Name).Select(c => new RequestableCategory(c.Id, c.Name)).ToListAsync(ct);

    public async Task<AssetRequestItem> CreateAsync(CreateAssetRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var reason = (req.Reason ?? "").Trim();
        if (reason.Length < ReasonMin || reason.Length > ReasonMax) f["reason"] = $"Explain it ({ReasonMin}–{ReasonMax} characters).";
        if (!Enum.TryParse<AssetRequestKind>(req.Kind, true, out var kind)) f["kind"] = "Choose what this is about.";
        if (req.NeededBy is { } nb && nb < DateOnly.FromDateTime(clock.UtcNow.UtcDateTime)) f["neededBy"] = "The date can't be in the past.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        Guid? categoryId = null, assetId = null;
        if (kind == AssetRequestKind.NewAsset)
        {
            if (req.CategoryId is null || !await db.AssetCategories.AnyAsync(c => c.Id == req.CategoryId && c.ArchivedAt == null, ct))
                throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["categoryId"] = "Choose what kind of asset you need." });
            categoryId = req.CategoryId;
        }
        else
        {
            var a = req.AssetId is null ? null : await db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.AssetId && x.ArchivedAt == null, ct);
            // reports are only for what the person holds; a wrong id looks exactly like a missing one so nobody can probe the register
            if (a is null || a.HolderUserId != actor.UserId) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["assetId"] = "Choose one of the assets you hold." });
            assetId = a.Id;
            if (await db.AssetRequests.AnyAsync(r => r.AssetId == assetId && r.Kind == kind && r.Status == AssetRequestStatus.Pending, ct)) throw DomainException.Conflict("There is already an open report like this for this asset.");
        }

        var ar = new AssetRequest { RequesterId = actor.UserId, Kind = kind, CategoryId = categoryId, AssetId = assetId, Reason = reason, NeededBy = req.NeededBy, CreatedAt = clock.UtcNow };
        db.AssetRequests.Add(ar);
        audit.Record("asset_request.create", "asset_request", ar.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["kind"] = kind.ToString() });
        var what = kind == AssetRequestKind.NewAsset ? (await db.AssetCategories.AsNoTracking().Where(c => c.Id == categoryId).Select(c => c.Name).FirstAsync(ct)) : (kind == AssetRequestKind.ReportDamaged ? "Damaged: " : "Lost: ") + await db.Assets.AsNoTracking().Where(x => x.Id == assetId).Select(x => x.Tag + " " + x.Name).FirstAsync(ct);
        await notify.RequestSubmittedAsync(actor.UserId, actor.Name, what, reason, ct);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw DomainException.Conflict("There is already an open report like this for this asset."); }
        return (await ItemsAsync(db.AssetRequests.Where(r => r.Id == ar.Id), ct)).Single();
    }

    public async Task<List<AssetRequestItem>> MineAsync(SessionPrincipal actor, CancellationToken ct = default)
        => await ItemsAsync(db.AssetRequests.Where(r => r.RequesterId == actor.UserId), ct);

    public async Task CancelAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var r = await db.AssetRequests.FirstOrDefaultAsync(x => x.Id == id && x.RequesterId == actor.UserId, ct) ?? throw DomainException.NotFound("Request");
        if (r.Status != AssetRequestStatus.Pending) throw DomainException.Conflict("This request was already decided.");
        r.Status = AssetRequestStatus.Cancelled; r.DecidedAt = clock.UtcNow;
        audit.Record("asset_request.cancel", "asset_request", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<AssetRequestItem>> ListAsync(string? status, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.AssetRequests.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<AssetRequestStatus>(status, true, out var st)) throw DomainException.Validation("Unknown status.", new Dictionary<string, string> { ["status"] = "Use pending, approved, rejected, cancelled or fulfilled." });
            q = q.Where(r => r.Status == st);
        }
        var total = await q.CountAsync(ct);
        return new PagedResult<AssetRequestItem>(await ItemsAsync(q, ct, page, pageSize), page, pageSize, total);
    }

    public async Task<int> PendingCountAsync(CancellationToken ct = default) => await db.AssetRequests.CountAsync(r => r.Status == AssetRequestStatus.Pending, ct);

    public async Task DecideAsync(Guid id, bool approve, DecideAssetRequest? body, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var note = body?.Note?.Trim();
        if (note is { Length: > 500 }) throw DomainException.Validation("The note is too long.", new Dictionary<string, string> { ["note"] = "Use at most 500 characters." });
        var r = await db.AssetRequests.Include(x => x.Asset).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Request");
        if (r.Status != AssetRequestStatus.Pending) throw DomainException.Conflict("This request was already decided.");
        if (r.RequesterId == actor.UserId)
        {
            audit.Record(approve ? "asset_request.approve" : "asset_request.reject", "asset_request", id.ToString(), Outcome.Denied, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["reason"] = "own request" });
            await db.SaveChangesAsync(ct);
            throw DomainException.DeniedBecause("You can't decide your own request. Ask someone else.");
        }

        await db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow;
            r.DecidedBy = actor.UserId; r.DecidedAt = now; r.DecisionNote = note;
            if (!approve) r.Status = AssetRequestStatus.Rejected;
            else if (r.Kind == AssetRequestKind.NewAsset) r.Status = AssetRequestStatus.Approved; // waits for a custodian to hand something over
            else
            {
                // a report acts on the asset right away, with the same rules as doing it by hand
                var a = r.Asset ?? throw DomainException.NotFound("Asset");
                if (a.HolderUserId != r.RequesterId)
                    throw DomainException.Conflict("The asset is no longer with the person who reported it. Reject this report.");
                var reasonText = $"Reported by the holder: {r.Reason}";
                if (r.Kind == AssetRequestKind.ReportDamaged) await custody.CheckInAsync(a.Id, new CheckInRequest("Damaged", reasonText, a.Version), actor, client, ct);
                else await custody.TransitionAsync(a.Id, new TransitionRequest("Lost", reasonText, a.Version), actor, client, ct);
                r.Status = AssetRequestStatus.Fulfilled; r.FulfilledAssetId = a.Id; r.FulfilledAt = now;
            }
            audit.Record(approve ? "asset_request.approve" : "asset_request.reject", "asset_request", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["kind"] = r.Kind.ToString() });
            var label = r.Kind == AssetRequestKind.NewAsset ? (await db.AssetCategories.AsNoTracking().Where(c => c.Id == r.CategoryId).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "equipment") : (r.Kind == AssetRequestKind.ReportDamaged ? "Damaged: " : "Lost: ") + (r.Asset?.Tag ?? "");
            await notify.RequestDecidedAsync(r.RequesterId, approve, label, note, ct);
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    /// <summary>A custodian hands a matching asset to the person whose request was approved. Uses the normal hand-out path, so every hand-out rule still applies.</summary>
    public async Task FulfilAsync(Guid id, FulfilAssetRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var r = await db.AssetRequests.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Request");
        if (r.Kind != AssetRequestKind.NewAsset || r.Status != AssetRequestStatus.Approved) throw DomainException.Conflict("Only an approved request for equipment can be fulfilled.");
        if (req.AssetId is null) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["assetId"] = "Choose the asset to hand over." });
        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == req.AssetId, ct) ?? throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["assetId"] = "Choose the asset to hand over." });
        if (a.CategoryId != r.CategoryId) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["assetId"] = "That asset is not of the kind that was requested." });

        await db.InTransactionAsync(async () =>
        {
            await custody.CheckOutAsync(a.Id, new CheckOutRequest(r.RequesterId, "Good", req.Note ?? $"Request: {r.Reason}", null, a.Version), actor, client, ct);
            r.Status = AssetRequestStatus.Fulfilled; r.FulfilledAssetId = a.Id; r.FulfilledAt = clock.UtcNow;
            audit.Record("asset_request.fulfil", "asset_request", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    private async Task<List<AssetRequestItem>> ItemsAsync(IQueryable<AssetRequest> q, CancellationToken ct, int? page = null, int? size = null)
    {
        var ordered = q.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id);
        var paged = page is null ? ordered : ordered.Skip((page.Value - 1) * size!.Value).Take(size.Value);
        var rows = await paged.AsNoTracking().Select(r => new
        {
            r.Id, r.RequesterId, RequesterName = r.Requester!.Name, RequesterEmail = r.Requester.Email, r.Kind, r.CategoryId, CategoryName = r.Category != null ? r.Category.Name : null,
            r.AssetId, AssetTag = r.Asset != null ? r.Asset.Tag : null, AssetName = r.Asset != null ? r.Asset.Name : null, r.Reason, r.NeededBy, r.Status, r.CreatedAt, r.DecidedBy, r.DecidedAt, r.DecisionNote, r.FulfilledAssetId,
        }).ToListAsync(ct);
        var deciders = rows.Where(r => r.DecidedBy != null).Select(r => r.DecidedBy!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => deciders.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var fulfilled = rows.Where(r => r.FulfilledAssetId != null).Select(r => r.FulfilledAssetId!.Value).Distinct().ToList();
        var tags = await db.Assets.AsNoTracking().Where(a => fulfilled.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Tag, ct);
        return rows.Select(r => new AssetRequestItem(r.Id, r.RequesterId, r.RequesterName, r.RequesterEmail, r.Kind.ToString(), r.CategoryId, r.CategoryName, r.AssetId, r.AssetTag, r.AssetName, r.Reason, r.NeededBy,
            r.Status.ToString(), r.CreatedAt, r.DecidedBy is { } d && names.TryGetValue(d, out var n) ? n : null, r.DecidedAt, r.DecisionNote, r.FulfilledAssetId is { } fa && tags.TryGetValue(fa, out var t) ? t : null)).ToList();
    }
}
