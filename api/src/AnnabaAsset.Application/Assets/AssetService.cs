using System.Globalization;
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

public sealed record AssetListItem(Guid Id, string Tag, string Name, Guid CategoryId, string CategoryName, string? SerialNo, string Stage, string Status,
    Guid? LocationId, string? LocationName, Guid? CostCenterId, string? CostCenterName, DateOnly? WarrantyUntil, bool Archived, DateTimeOffset CreatedAt, Guid? HolderUserId = null, string? HolderName = null, Guid? PhotoId = null, Guid? ParentAssetId = null, int ChildCount = 0);

/// <summary><c>AcquisitionCost</c> is omitted from the JSON entirely unless the caller holds <c>assets.view_cost</c> (PRD AST-013).</summary>
public sealed record AssetDetail(Guid Id, string Tag, string Name, Guid CategoryId, string CategoryName, string? SerialNo, string Stage, string Status,
    Guid? LocationId, string? LocationName, Guid? CostCenterId, string? CostCenterName, DateOnly? AcquisitionDate, string Currency, DateOnly? WarrantyUntil,
    string? Notes, Dictionary<string, JsonElement> CustomFields, int Version, bool Archived, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? AcquisitionCost, Guid? HolderUserId = null, string? HolderName = null, Guid? PhotoId = null,
    Guid? VendorId = null, string? VendorName = null, Guid? ModelId = null, string? ModelName = null, Guid? ParentAssetId = null, string? ParentTag = null, string? ParentName = null, int ChildCount = 0);

public sealed record SaveAsset(string? Name, Guid? CategoryId, string? SerialNo, string? Status, Guid? LocationId, Guid? CostCenterId, DateOnly? AcquisitionDate,
    decimal? AcquisitionCost, string? Currency, DateOnly? WarrantyUntil, string? Notes, Dictionary<string, JsonElement>? CustomFields, int? Version,
    Guid? VendorId = null, Guid? ModelId = null, Guid? ParentAssetId = null);

public sealed record BulkCreateAssets(SaveAsset? Template, int? Count, List<string>? SerialNos);
public sealed record BulkCreated(Guid Id, string Tag, string Name, string? SerialNo);

public sealed record AssetEventItem(long Id, DateTimeOffset Ts, string Actor, string Type, string? FromStatus, string? ToStatus, string? Reason);

public sealed record CountItem(string Label, int Count);
public sealed record CostItem(string Currency, decimal Total);
/// <summary><c>CostByCurrency</c> is omitted unless the caller holds <c>assets.view_cost</c>.</summary>
public sealed record AssetSummary(int Total, int Archived, List<CountItem> ByStatus, List<CountItem> ByCategory, List<CountItem> ByLocation, int WarrantyExpiringSoon, int WarrantyExpired, int WithoutLocation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CostItem>? CostByCurrency);

public sealed record AssetQuery(string? Q, Guid? CategoryId, string? Status, Guid? LocationId, Guid? CostCenterId, bool Archived, string? Sort, int Page, int PageSize, Guid? ParentId = null, DateTimeOffset? UpdatedSince = null, Guid? HolderUserId = null, string? Warranty = null);

/// <summary>PRD AST-001…004, 008, 012, 013. Tag numbering is atomic, edits use optimistic concurrency, nothing is deleted, every change is audited and put on the asset's timeline in the same transaction.</summary>
public sealed class AssetService(IAppDb db, IClock clock, AuditWriter audit, AuthorizationService authz, ITenantContext tenant)
{
    public const int PageSizeMax = 100;
    private static readonly AssetStatus[] Phase1Statuses = [AssetStatus.InStock, AssetStatus.InUse];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ───────── reads ─────────
    public async Task<PagedResult<AssetListItem>> ListAsync(AssetQuery q, CancellationToken ct = default)
    {
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, PageSizeMax);
        var query = db.Assets.AsNoTracking().Where(a => q.Archived ? a.ArchivedAt != null : a.ArchivedAt == null);
        if (q.CategoryId is { } cat) query = query.Where(a => a.CategoryId == cat);
        if (q.LocationId is { } loc) query = query.Where(a => a.LocationId == loc);
        if (q.CostCenterId is { } cc) query = query.Where(a => a.CostCenterId == cc);
        if (q.ParentId is { } par) query = query.Where(a => a.ParentAssetId == par);
        if (q.UpdatedSince is { } since) query = query.Where(a => a.UpdatedAt >= since);
        if (q.HolderUserId is { } holder) query = query.Where(a => a.HolderUserId == holder);
        if (!string.IsNullOrWhiteSpace(q.Warranty))
        {
            // the same day boundaries as the summary tiles: "soon" is today..today+30, "expired" is before today
            var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime); var soon = today.AddDays(30);
            query = q.Warranty.Trim().ToLowerInvariant() switch
            {
                "expired" => query.Where(a => a.WarrantyUntil != null && a.WarrantyUntil < today),
                "soon" => query.Where(a => a.WarrantyUntil != null && a.WarrantyUntil >= today && a.WarrantyUntil <= soon),
                "active" => query.Where(a => a.WarrantyUntil != null && a.WarrantyUntil >= today),
                "none" => query.Where(a => a.WarrantyUntil == null),
                _ => throw DomainException.Validation("Unknown warranty filter.", new Dictionary<string, string> { ["warranty"] = "Use expired, soon, active or none." }),
            };
        }
        if (!string.IsNullOrWhiteSpace(q.Status) && !q.Status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<AssetStatus>(q.Status, true, out var st)) throw DomainException.Validation("Unknown status.", new Dictionary<string, string> { ["status"] = "Use a valid asset status." });
            query = query.Where(a => a.Status == st);
        }
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            // lower(col) LIKE '%term%' (with %, _ and \ escaped) is what the trigram indexes on lower(tag), lower(name) and lower(serial_no) serve
            var like = "%" + q.Q.Trim().ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var chip = AssetIdentifierService.Normalize(q.Q); // a scanned chip code finds its asset (the active one, or one that was replaced)
            query = query.Where(a => EF.Functions.Like(a.Tag.ToLower(), like, "\\") || EF.Functions.Like(a.Name.ToLower(), like, "\\") || (a.SerialNo != null && EF.Functions.Like(a.SerialNo.ToLower(), like, "\\"))
                || (chip != null && db.AssetIdentifiers.Any(i => i.AssetId == a.Id && i.Value == chip)));
        }
        var total = await query.CountAsync(ct);
        query = (q.Sort ?? "-created").ToLowerInvariant() switch
        {
            "tag" => query.OrderBy(a => a.Tag),
            "-tag" => query.OrderByDescending(a => a.Tag),
            "name" => query.OrderBy(a => a.Name).ThenBy(a => a.Tag),
            "-name" => query.OrderByDescending(a => a.Name).ThenBy(a => a.Tag),
            "created" => query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Tag),
            "warranty" => query.OrderBy(a => a.WarrantyUntil == null).ThenBy(a => a.WarrantyUntil).ThenBy(a => a.Tag),
            _ => query.OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Tag),
        };
        var rows = await query.Skip((page - 1) * size).Take(size).Select(a => new AssetListItem(a.Id, a.Tag, a.Name, a.CategoryId, a.Category!.Name, a.SerialNo, a.Stage.ToString(), a.Status.ToString(),
            a.LocationId, a.Location != null ? a.Location.Name : null, a.CostCenterId, a.CostCenter != null ? a.CostCenter.Name : null, a.WarrantyUntil, a.ArchivedAt != null, a.CreatedAt, a.HolderUserId, a.Holder != null ? a.Holder.Name : null, db.AssetAttachments.Where(x => x.AssetId == a.Id && x.IsPrimary).Select(x => (Guid?)x.Id).FirstOrDefault(), a.ParentAssetId, db.Assets.Count(c => c.ParentAssetId == a.Id && c.ArchivedAt == null))).ToListAsync(ct);
        return new PagedResult<AssetListItem>(rows, page, size, total);
    }

    public async Task<AssetDetail> GetAsync(Guid id, SessionPrincipal actor, CancellationToken ct = default)
        => await DetailAsync(db.Assets.AsNoTracking().Where(a => a.Id == id), actor, ct) ?? throw DomainException.NotFound("Asset");

    public async Task<AssetDetail> GetByTagAsync(string tag, SessionPrincipal actor, CancellationToken ct = default)
    {
        var t = (tag ?? "").Trim().ToUpperInvariant();
        return await DetailAsync(db.Assets.AsNoTracking().Where(a => a.Tag == t), actor, ct) ?? throw DomainException.NotFound("Asset");
    }

    /// <summary>For the integration API: the same detail as the screens, with the cost included only when the key carries the costs scope.</summary>
    public async Task<AssetDetail> GetForKeyAsync(Guid id, bool includeCost, CancellationToken ct = default)
        => await DetailAsync(db.Assets.AsNoTracking().Where(a => a.Id == id), includeCost, ct) ?? throw DomainException.NotFound("Asset");
    public async Task<AssetDetail> GetByTagForKeyAsync(string tag, bool includeCost, CancellationToken ct = default)
    {
        var t = (tag ?? "").Trim().ToUpperInvariant();
        return await DetailAsync(db.Assets.AsNoTracking().Where(a => a.Tag == t), includeCost, ct) ?? throw DomainException.NotFound("Asset");
    }

    public async Task<List<AssetEventItem>> EventsAsync(Guid id, CancellationToken ct = default)
    {
        if (!await db.Assets.AnyAsync(a => a.Id == id, ct)) throw DomainException.NotFound("Asset");
        return await db.AssetEvents.AsNoTracking().Where(e => e.AssetId == id).OrderByDescending(e => e.Ts).ThenByDescending(e => e.Id).Take(500)
            .Select(e => new AssetEventItem(e.Id, e.Ts, e.ActorLabel, e.Type, e.FromStatus, e.ToStatus, e.Reason)).ToListAsync(ct);
    }

    private async Task<AssetDetail?> DetailAsync(IQueryable<Asset> q, SessionPrincipal actor, CancellationToken ct) => await DetailAsync(q, await CanSeeCostAsync(actor, ct), ct);

    private async Task<AssetDetail?> DetailAsync(IQueryable<Asset> q, bool canCost, CancellationToken ct)
    {
        var a = await q.Include(x => x.Category).Include(x => x.Location).Include(x => x.CostCenter).Include(x => x.Holder).FirstOrDefaultAsync(ct);
        if (a is null) return null;
        var parent = a.ParentAssetId is null ? null : await db.Assets.AsNoTracking().Where(p => p.Id == a.ParentAssetId).Select(p => new { p.Tag, p.Name }).FirstOrDefaultAsync(ct);
        return new AssetDetail(a.Id, a.Tag, a.Name, a.CategoryId, a.Category!.Name, a.SerialNo, a.Stage.ToString(), a.Status.ToString(), a.LocationId, a.Location?.Name, a.CostCenterId, a.CostCenter?.Name,
            a.AcquisitionDate, a.Currency, a.WarrantyUntil, a.Notes, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(a.CustomFieldsJson, Json) ?? [], a.Version, a.ArchivedAt != null,
            a.CreatedAt, a.UpdatedAt, canCost ? a.AcquisitionCost : null, a.HolderUserId, a.Holder?.Name, await db.AssetAttachments.Where(x => x.AssetId == a.Id && x.IsPrimary).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct),
            a.VendorId, a.VendorId == null ? null : await db.Vendors.Where(v => v.Id == a.VendorId).Select(v => v.Name).FirstOrDefaultAsync(ct),
            a.ModelId, a.ModelId == null ? null : await db.AssetModels.Where(m => m.Id == a.ModelId).Select(m => m.Brand + " " + m.Name).FirstOrDefaultAsync(ct),
            a.ParentAssetId, parent?.Tag, parent?.Name, await db.Assets.CountAsync(c => c.ParentAssetId == a.Id && c.ArchivedAt == null, ct));
    }

    private async Task<bool> CanSeeCostAsync(SessionPrincipal actor, CancellationToken ct)
        => (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsViewCost);

    // ───────── writes ─────────
    public async Task<AssetDetail> CreateAsync(SaveAsset req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var canCost = await CanSeeCostAsync(actor, ct);
        var v = await ValidateAsync(req, null, canCost, ct);
        var id = await db.InTransactionAsync(async () =>
        {
            var year = clock.UtcNow.Year;
            var tag = await NextTagAsync(v.Category.CodePrefix, year, ct);
            var now = clock.UtcNow;
            var a = new Asset
            {
                Tag = tag, Name = v.Name, CategoryId = v.Category.Id, SerialNo = v.SerialNo, Stage = AssetStage.Operational, Status = v.Status, LocationId = req.LocationId, CostCenterId = req.CostCenterId,
                AcquisitionDate = req.AcquisitionDate, AcquisitionCost = canCost ? req.AcquisitionCost : null, Currency = v.Currency, WarrantyUntil = req.WarrantyUntil, Notes = v.Notes,
                CustomFieldsJson = v.CustomFieldsJson, CreatedAt = now, CreatedBy = actor.UserId, UpdatedAt = now, UpdatedBy = actor.UserId,
                VendorId = req.VendorId, ModelId = req.ModelId, ParentAssetId = req.ParentAssetId,
            };
            db.Assets.Add(a);
            db.AssetEvents.Add(Event(a.Id, actor, "created", null, a.Status.ToString(), null, new { tag }));
            audit.Record("asset.create", "asset", a.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = tag, ["name"] = a.Name });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { throw DomainException.Conflict("The asset couldn't be saved because of a clash. Please try again."); }
            return a.Id;
        }, ct);
        return await GetAsync(id, actor, ct);
    }

    public async Task<AssetDetail> UpdateAsync(Guid id, SaveAsset req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Asset");
        if (a.ArchivedAt is not null) throw DomainException.Invariant("Archived assets can't be edited. Restore it first.");
        if (a.Status is not (AssetStatus.InStock or AssetStatus.InUse)) throw DomainException.Invariant("This asset's status is managed by its lifecycle and can't be edited here.");
        AssetMasterService.CheckVersion(a.Version, req.Version);
        var canCost = await CanSeeCostAsync(actor, ct);
        var v = await ValidateAsync(req, a, canCost, ct);

        var diff = new List<AuditDiff>();
        void D(string f, string? before, string? after) { if ((before ?? "") != (after ?? "")) diff.Add(new(f, before ?? "", after ?? "")); }
        D("name", a.Name, v.Name); D("categoryId", a.CategoryId.ToString(), v.Category.Id.ToString()); D("serialNo", a.SerialNo, v.SerialNo);
        D("status", a.Status.ToString(), v.Status.ToString()); D("locationId", a.LocationId?.ToString(), req.LocationId?.ToString()); D("costCenterId", a.CostCenterId?.ToString(), req.CostCenterId?.ToString());
        D("acquisitionDate", a.AcquisitionDate?.ToString("yyyy-MM-dd"), req.AcquisitionDate?.ToString("yyyy-MM-dd")); D("warrantyUntil", a.WarrantyUntil?.ToString("yyyy-MM-dd"), req.WarrantyUntil?.ToString("yyyy-MM-dd"));
        D("vendorId", a.VendorId?.ToString(), req.VendorId?.ToString()); D("modelId", a.ModelId?.ToString(), req.ModelId?.ToString()); D("parentAssetId", a.ParentAssetId?.ToString(), req.ParentAssetId?.ToString());
        D("notes", a.Notes, v.Notes); D("currency", a.Currency, v.Currency); D("customFields", a.CustomFieldsJson, v.CustomFieldsJson);
        if (canCost && a.AcquisitionCost != req.AcquisitionCost) diff.Add(new("acquisitionCost", "[hidden]", "[hidden]")); // never write amounts into the audit trail

        var from = a.Status;
        a.Name = v.Name; a.CategoryId = v.Category.Id; a.SerialNo = v.SerialNo; a.Status = v.Status; a.LocationId = req.LocationId; a.CostCenterId = req.CostCenterId;
        a.VendorId = req.VendorId; a.ModelId = req.ModelId; a.ParentAssetId = req.ParentAssetId;
        a.AcquisitionDate = req.AcquisitionDate; a.WarrantyUntil = req.WarrantyUntil; a.Notes = v.Notes; a.Currency = v.Currency; a.CustomFieldsJson = v.CustomFieldsJson;
        if (canCost) a.AcquisitionCost = req.AcquisitionCost;
        a.Version++; a.UpdatedAt = clock.UtcNow; a.UpdatedBy = actor.UserId;

        if (diff.Count > 0)
        {
            db.AssetEvents.Add(Event(a.Id, actor, "updated", from != a.Status ? from.ToString() : null, from != a.Status ? a.Status.ToString() : null, null, new { fields = diff.Select(d => d.Field) }));
            audit.Record("asset.update", "asset", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag }, diff);
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        return await GetAsync(id, actor, ct);
    }

    public async Task SetArchivedAsync(Guid id, bool archive, string? reason, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        reason = reason?.Trim();
        if (archive && (string.IsNullOrEmpty(reason) || reason.Length is < 3 or > 500))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["reason"] = "Say why you are archiving it (3–500 characters)." });
        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Asset");
        if (archive == (a.ArchivedAt is not null)) return;
        if (archive && await db.Assets.AnyAsync(c => c.ParentAssetId == id && c.ArchivedAt == null, ct)) throw DomainException.Invariant("This asset still has parts. Archive or move them first.");
        if (!archive)
        {
            // the category must still be usable
            if (await db.AssetCategories.AnyAsync(c => c.Id == a.CategoryId && c.ArchivedAt != null, ct)) throw DomainException.Invariant("Restore the asset's category first.");
        }
        a.ArchivedAt = archive ? clock.UtcNow : null; a.Version++; a.UpdatedAt = clock.UtcNow; a.UpdatedBy = actor.UserId;
        db.AssetEvents.Add(Event(a.Id, actor, archive ? "archived" : "restored", null, null, archive ? reason : null, null));
        audit.Record(archive ? "asset.archive" : "asset.restore", "asset", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Runs every rule of a create without writing anything (used by the import's dry run).</summary>
    public async Task PreviewAsync(SaveAsset req, SessionPrincipal actor, CancellationToken ct = default)
        => await ValidateAsync(req, null, await CanSeeCostAsync(actor, ct), ct);

    // ───────── summary (dashboard) ─────────
    public async Task<AssetSummary> SummaryAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var live = db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null);
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime); var soon = today.AddDays(30);
        // one pass for the headline numbers instead of one query each
        var head = await live.GroupBy(_ => 1).Select(g => new { Soon = g.Count(a => a.WarrantyUntil != null && a.WarrantyUntil >= today && a.WarrantyUntil <= soon), Expired = g.Count(a => a.WarrantyUntil != null && a.WarrantyUntil < today), NoLoc = g.Count(a => a.LocationId == null) }).FirstOrDefaultAsync(ct);
        var byStatus = await live.GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        // Grouped on the key column with anonymous results, then shaped in memory: it keeps the SQL plain and the ordering explicit.
        var byCat = (await live.GroupBy(a => a.CategoryId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct)).ToList();
        var catNames = await db.AssetCategories.AsNoTracking().Select(c => new { c.Id, c.Name }).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var topCats = byCat.Select(x => new CountItem(catNames.GetValueOrDefault(x.Key, "?"), x.N)).OrderByDescending(x => x.Count).ThenBy(x => x.Label).Take(8).ToList();
        var byLocRaw = await live.Where(a => a.LocationId != null).GroupBy(a => a.LocationId!.Value).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var locNames = await db.Locations.AsNoTracking().Select(l => new { l.Id, l.Name }).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var topLocs = byLocRaw.Select(x => new CountItem(locNames.GetValueOrDefault(x.Key, "?"), x.N)).OrderByDescending(x => x.Count).ThenBy(x => x.Label).Take(8).ToList();
        var total = byStatus.Sum(x => x.N);
        var expiring = head?.Soon ?? 0; var expired = head?.Expired ?? 0; var noLoc = head?.NoLoc ?? 0;
        var archived = await db.Assets.CountAsync(a => a.ArchivedAt != null, ct);
        List<CostItem>? cost = null;
        if (await CanSeeCostAsync(actor, ct))
            cost = (await live.Where(a => a.AcquisitionCost != null).GroupBy(a => a.Currency).Select(g => new { Cur = g.Key, Sum = g.Sum(a => a.AcquisitionCost!.Value) }).ToListAsync(ct))
                .Select(x => new CostItem(x.Cur, x.Sum)).OrderBy(x => x.Currency).ToList();
        return new AssetSummary(total, archived, byStatus.Select(x => new CountItem(x.Key.ToString(), x.N)).OrderByDescending(x => x.Count).ToList(), topCats, topLocs, expiring, expired, noLoc, cost);
    }

    // ───────── internals ─────────
    public const int MaxDepth = 5;

    /// <summary>How many levels of parts hang below this asset (0 when it has none).</summary>
    private async Task<int> SubtreeDepthAsync(Guid id, CancellationToken ct)
    {
        var level = new List<Guid> { id }; var depth = 0;
        while (depth < MaxDepth + 2)
        {
            level = await db.Assets.AsNoTracking().Where(a => a.ParentAssetId != null && level.Contains(a.ParentAssetId.Value)).Select(a => a.Id).ToListAsync(ct);
            if (level.Count == 0) break; depth++;
        }
        return depth;
    }

    /// <summary>PRD AST-007: several identical assets in one go. Everything succeeds or nothing is saved; each gets its own tag.</summary>
    public async Task<List<BulkCreated>> BulkCreateAsync(BulkCreateAssets req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        if (req.Template is null) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["template"] = "Describe the asset to create." });
        if (req.Count is null or < 2 or > 100) f["count"] = "Create between 2 and 100 assets at a time.";
        var serials = (req.SerialNos ?? []).Select(s => (s ?? "").Trim()).ToList();
        if (req.Count is { } c && serials.Count > c) f["serialNos"] = "There are more serial numbers than assets.";
        else if (serials.Where(s => s.Length > 0).GroupBy(s => s, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) f["serialNos"] = "A serial number is listed twice.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var made = new List<BulkCreated>();
        await db.InTransactionAsync(async () =>
        {
            for (var i = 0; i < req.Count!.Value; i++)
            {
                var serial = i < serials.Count && serials[i].Length > 0 ? serials[i] : null;
                var d = await CreateAsync(req.Template with { SerialNo = serial }, actor, client, ct);
                made.Add(new BulkCreated(d.Id, d.Tag, d.Name, d.SerialNo));
            }
            audit.Record("asset.bulk_create", "asset", null, Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["count"] = made.Count.ToString(), ["first"] = made[0].Tag, ["last"] = made[^1].Tag });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
        return made;
    }

    private sealed record Valid(string Name, AssetCategory Category, string? SerialNo, AssetStatus Status, string Currency, string? Notes, string CustomFieldsJson);

    private async Task<Valid> ValidateAsync(SaveAsset req, Asset? current, bool canCost, CancellationToken ct)
    {
        var f = new Dictionary<string, string>();
        var name = (req.Name ?? "").Trim();
        var serial = string.IsNullOrWhiteSpace(req.SerialNo) ? null : req.SerialNo.Trim();
        var notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        var currency = (req.Currency ?? current?.Currency ?? "IDR").Trim().ToUpperInvariant();
        if (name.Length is < 2 or > 200) f["name"] = "Use 2–200 characters.";
        if (serial is { Length: > 120 }) f["serialNo"] = "Use at most 120 characters.";
        if (notes is { Length: > 2000 }) f["notes"] = "Use at most 2000 characters.";
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) f["currency"] = "Use a 3-letter currency code such as IDR.";
        if (canCost && req.AcquisitionCost is < 0 or > 9_999_999_999_999m) f["acquisitionCost"] = "Enter a positive amount.";
        if (req.AcquisitionDate is { } ad && ad > DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(1)) f["acquisitionDate"] = "The acquisition date can't be in the future.";
        if (req.AcquisitionDate is { } d1 && req.WarrantyUntil is { } d2 && d2 < d1) f["warrantyUntil"] = "Warranty can't end before the acquisition date.";

        var status = AssetStatus.InStock;
        if (!string.IsNullOrWhiteSpace(req.Status))
        {
            if (!Enum.TryParse<AssetStatus>(req.Status, true, out status) || !Phase1Statuses.Contains(status)) f["status"] = "Choose In stock or In use.";
        }
        else if (current is not null) status = current.Status;
        // Someone holding it means it is in use; handing out and taking back are the only ways to change that.
        if (current?.HolderUserId is not null) { if (status != AssetStatus.InUse && !string.IsNullOrWhiteSpace(req.Status)) f["status"] = "This asset is with someone. Check it in first."; status = AssetStatus.InUse; }

        AssetCategory? category = null;
        if (req.CategoryId is null) f["categoryId"] = "Choose a category.";
        else
        {
            category = await db.AssetCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == req.CategoryId, ct);
            if (category is null || (category.ArchivedAt is not null && category.Id != current?.CategoryId)) f["categoryId"] = "Choose an active category.";
        }
        var keepLoc = current?.LocationId; var keepCc = current?.CostCenterId; // an archived location/cost center already on the asset may stay
        if (req.LocationId is { } lid && !await db.Locations.AnyAsync(l => l.Id == lid && (l.ArchivedAt == null || l.Id == keepLoc), ct)) f["locationId"] = "Choose an active location.";
        if (req.CostCenterId is { } cid && !await db.CostCenters.AnyAsync(c => c.Id == cid && (c.ArchivedAt == null || c.Id == keepCc), ct)) f["costCenterId"] = "Choose an active cost center.";

        // vendor, model and parent (an archived one already on the asset may stay)
        var keepVendor = current?.VendorId; var keepModel = current?.ModelId; var keepParent = current?.ParentAssetId;
        if (req.VendorId is { } vid && !await db.Vendors.AnyAsync(x => x.Id == vid && (x.ArchivedAt == null || x.Id == keepVendor), ct)) f["vendorId"] = "Choose an active vendor.";
        if (req.ModelId is { } mid)
        {
            var m = await db.AssetModels.AsNoTracking().FirstOrDefaultAsync(x => x.Id == mid && (x.ArchivedAt == null || x.Id == keepModel), ct);
            if (m is null) f["modelId"] = "Choose an active model.";
            else if (category is not null && m.CategoryId != category.Id) f["modelId"] = "That model belongs to another category.";
        }
        if (req.ParentAssetId is { } pid)
        {
            if (current is not null && pid == current.Id) f["parentAssetId"] = "An asset can't be part of itself.";
            else
            {
                var parent = await db.Assets.AsNoTracking().Where(x => x.Id == pid && (x.ArchivedAt == null || x.Id == keepParent)).Select(x => new { x.Id, x.ParentAssetId }).FirstOrDefaultAsync(ct);
                if (parent is null) f["parentAssetId"] = "Choose an active asset.";
                else
                {
                    // walk up from the parent: meeting the asset itself would make a loop, and the chain may not get too deep
                    var depth = 1; var cur = parent.ParentAssetId; var loop = false;
                    while (cur is { } up && depth < 20) { if (current is not null && up == current.Id) { loop = true; break; } depth++; cur = await db.Assets.AsNoTracking().Where(x => x.Id == up).Select(x => x.ParentAssetId).FirstOrDefaultAsync(ct); }
                    if (loop) f["parentAssetId"] = "That would make the asset part of its own part.";
                    else if (depth + 1 + (current is null ? 0 : await SubtreeDepthAsync(current.Id, ct)) > MaxDepth) f["parentAssetId"] = $"Parts can be nested at most {MaxDepth} levels deep.";
                }
            }
        }

        var customJson = "{}";
        if (category is not null)
        {
            var (cleaned, errs) = ValidateCustomFields(AssetMasterService.ParseFields(category.CustomFieldDefsJson), req.CustomFields);
            if (errs.Count > 0) f["customFields"] = string.Join(" ", errs);
            customJson = JsonSerializer.Serialize(cleaned, Json);
        }
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        return new Valid(name, category!, serial, status, currency, notes, customJson);
    }

    private static (Dictionary<string, object?> Clean, List<string> Errors) ValidateCustomFields(List<CustomFieldDef> defs, Dictionary<string, JsonElement>? input)
    {
        var clean = new Dictionary<string, object?>(); var errors = new List<string>();
        input ??= [];
        foreach (var key in input.Keys.Where(k => defs.All(d => d.Key != k))) errors.Add($"'{key}' isn't a field of this category.");
        foreach (var d in defs)
        {
            var has = input.TryGetValue(d.Key, out var el) && el.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
                && !(el.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(el.GetString()));
            if (!has) { if (d.Required) errors.Add($"{d.Label} is required."); continue; }
            switch (d.Type)
            {
                case "text":
                    var s = el.ValueKind == JsonValueKind.String ? el.GetString()!.Trim() : null;
                    if (s is null || s.Length > 500) errors.Add($"{d.Label}: use text up to 500 characters."); else clean[d.Key] = s;
                    break;
                case "number":
                    if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var n)) clean[d.Key] = n; else errors.Add($"{d.Label}: enter a number.");
                    break;
                case "date":
                    if (el.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(el.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) clean[d.Key] = dt.ToString("yyyy-MM-dd");
                    else errors.Add($"{d.Label}: enter a date (YYYY-MM-DD).");
                    break;
                case "select":
                    var pick = el.ValueKind == JsonValueKind.String ? el.GetString() : null;
                    if (pick is not null && d.Options is not null && d.Options.Contains(pick)) clean[d.Key] = pick; else errors.Add($"{d.Label}: choose one of the options.");
                    break;
                case "bool":
                    if (el.ValueKind is JsonValueKind.True or JsonValueKind.False) clean[d.Key] = el.GetBoolean(); else errors.Add($"{d.Label}: choose yes or no.");
                    break;
            }
        }
        return (clean, errors);
    }

    /// <summary>Takes the next number for (organisation, prefix, year). The UPDATE row-locks the counter until this transaction ends, so two requests can never receive the same number.</summary>
    private async Task<string> NextTagAsync(string prefix, int year, CancellationToken ct)
    {
        var tid = tenant.TenantId;
        await db.ExecuteSqlAsync($"INSERT INTO asset_tag_counters (tenant_id, prefix, year, last) VALUES ({tid}, {prefix}, {year}, 0) ON CONFLICT DO NOTHING", ct);
        await db.ExecuteSqlAsync($"UPDATE asset_tag_counters SET last = last + 1 WHERE tenant_id = {tid} AND prefix = {prefix} AND year = {year}", ct);
        var last = await db.AssetTagCounters.AsNoTracking().Where(c => c.Prefix == prefix && c.Year == year).Select(c => c.Last).SingleAsync(ct);
        return $"{prefix}-{year}-{last:D6}";
    }

    private AssetEvent Event(Guid assetId, SessionPrincipal actor, string type, string? from, string? to, string? reason, object? meta)
        => new() { AssetId = assetId, Ts = clock.UtcNow, ActorId = actor.UserId, ActorLabel = actor.Email, Type = type, FromStatus = from, ToStatus = to, Reason = reason, MetaJson = meta is null ? null : JsonSerializer.Serialize(meta, Json) };
}
