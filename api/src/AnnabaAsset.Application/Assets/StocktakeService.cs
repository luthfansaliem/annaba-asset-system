using System.Text;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Application.Users;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Assets;

public sealed record StartStocktake(string? Name, Guid? LocationId, Guid? CategoryId);
public sealed record CountRequest(string? Tag, string? Result, Guid? LocationId, string? Note);
public sealed record ResolveRequest(string? Resolution, string? Note);
public sealed record StocktakeSummary(Guid Id, string Name, string Status, string? ScopeLocationName, string? ScopeCategoryName, DateTimeOffset StartedAt, string? StartedByName, DateTimeOffset? ClosedAt,
    int Expected, int Found, int Missing, int FoundElsewhere, int Damaged, int Pending, int Unexpected, int Unresolved, double FoundPercent);
public sealed record StocktakeItemRow(Guid Id, Guid AssetId, string Tag, string Name, string CategoryName, bool Unexpected, string? ExpectedLocation, string Result, string? FoundLocation, DateTimeOffset? CountedAt,
    string? CountedByName, string? Note, string Resolution, string? ResolutionNote, bool NeedsResolution);
public sealed record CountResult(StocktakeItemRow Item, bool Recount);

/// <summary>
/// PRD STK-001…005. A physical count: the expected list is frozen at the start, people scan what they find, the rest is "missing", and every difference has to be
/// resolved (location corrected, marked lost, sent to maintenance or explained) before the count can be closed. Only one count is open at a time.
/// </summary>
public sealed class StocktakeService(IAppDb db, IClock clock, AuditWriter audit, AssetCustodyService custody)
{
    public const int MaxAssets = 20_000;
    private static readonly AssetStatus[] Countable = [AssetStatus.InStock, AssetStatus.InUse, AssetStatus.InMaintenance];

    // ───────── reads ─────────
    public async Task<List<StocktakeSummary>> ListAsync(CancellationToken ct = default)
    {
        var ids = await db.Stocktakes.AsNoTracking().OrderByDescending(s => s.StartedAt).Take(100).Select(s => s.Id).ToListAsync(ct);
        var list = new List<StocktakeSummary>();
        foreach (var id in ids) list.Add(await SummaryAsync(id, ct));
        return list;
    }

    public async Task<StocktakeSummary> SummaryAsync(Guid id, CancellationToken ct = default)
    {
        var s = await db.Stocktakes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Stocktake");
        var counts = await db.StocktakeItems.AsNoTracking().Where(i => i.StocktakeId == id).GroupBy(i => new { i.Result, i.IsUnexpected })
            .Select(g => new { g.Key.Result, g.Key.IsUnexpected, N = g.Count() }).ToListAsync(ct);
        int N(StocktakeResult r, bool unexpected = false) => counts.Where(c => c.Result == r && c.IsUnexpected == unexpected).Sum(c => c.N);
        var unexpectedCount = counts.Where(c => c.IsUnexpected).Sum(c => c.N);
        var expected = counts.Where(c => !c.IsUnexpected).Sum(c => c.N);
        var found = N(StocktakeResult.Found) + N(StocktakeResult.FoundElsewhere) + N(StocktakeResult.Damaged);
        var unresolved = await db.StocktakeItems.CountAsync(i => i.StocktakeId == id && i.Resolution == StocktakeResolution.None
            && (i.Result == StocktakeResult.Missing || i.Result == StocktakeResult.FoundElsewhere || i.Result == StocktakeResult.Damaged || i.IsUnexpected), ct);
        var locName = s.ScopeLocationId is { } l ? await db.Locations.AsNoTracking().Where(x => x.Id == l).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var catName = s.ScopeCategoryId is { } c ? await db.AssetCategories.AsNoTracking().Where(x => x.Id == c).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var starter = s.StartedBy is { } u ? await db.Users.AsNoTracking().Where(x => x.Id == u).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        return new StocktakeSummary(s.Id, s.Name, s.Status.ToString(), locName, catName, s.StartedAt, starter, s.ClosedAt, expected, found, N(StocktakeResult.Missing), N(StocktakeResult.FoundElsewhere), N(StocktakeResult.Damaged),
            N(StocktakeResult.Pending), unexpectedCount, unresolved, expected == 0 ? 0 : Math.Round(100.0 * found / expected, 1));
    }

    public async Task<PagedResult<StocktakeItemRow>> ItemsAsync(Guid id, string? filter, string? q, int page, int pageSize, CancellationToken ct = default)
    {
        if (!await db.Stocktakes.AnyAsync(s => s.Id == id, ct)) throw DomainException.NotFound("Stocktake");
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.StocktakeItems.AsNoTracking().Where(i => i.StocktakeId == id);
        query = (filter ?? "all").ToLowerInvariant() switch
        {
            "pending" => query.Where(i => i.Result == StocktakeResult.Pending),
            "found" => query.Where(i => i.Result == StocktakeResult.Found),
            "missing" => query.Where(i => i.Result == StocktakeResult.Missing),
            "elsewhere" => query.Where(i => i.Result == StocktakeResult.FoundElsewhere),
            "damaged" => query.Where(i => i.Result == StocktakeResult.Damaged),
            "unexpected" => query.Where(i => i.IsUnexpected),
            "unresolved" => query.Where(i => i.Resolution == StocktakeResolution.None && (i.Result == StocktakeResult.Missing || i.Result == StocktakeResult.FoundElsewhere || i.Result == StocktakeResult.Damaged || i.IsUnexpected)),
            "all" => query,
            _ => throw DomainException.Validation("Unknown filter.", new Dictionary<string, string> { ["filter"] = "Use all, pending, found, missing, elsewhere, damaged, unexpected or unresolved." }),
        };
        if (!string.IsNullOrWhiteSpace(q)) { var term = q.Trim().ToLowerInvariant(); query = query.Where(i => i.Asset!.Tag.ToLower().Contains(term) || i.Asset.Name.ToLower().Contains(term)); }
        var total = await query.CountAsync(ct);
        var data = await RowsAsync(query.OrderBy(i => i.Asset!.Tag).Skip((page - 1) * pageSize).Take(pageSize), ct);
        return new PagedResult<StocktakeItemRow>(data, page, pageSize, total);
    }


    private async Task<List<StocktakeItemRow>> RowsAsync(IQueryable<StocktakeItem> query, CancellationToken ct)
    {
        var rows = await query.Select(i => new
        {
            i.Id, i.AssetId, i.Asset!.Tag, i.Asset.Name, Category = i.Asset.Category!.Name, i.IsUnexpected, i.ExpectedLocationId, i.Result, i.FoundLocationId, i.CountedAt, i.CountedBy, i.Note, i.Resolution, i.ResolutionNote,
        }).ToListAsync(ct);
        var locIds = rows.SelectMany(r => new[] { r.ExpectedLocationId, r.FoundLocationId }).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        var locs = await db.Locations.AsNoTracking().Where(l => locIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var userIds = rows.Where(r => r.CountedBy != null).Select(r => r.CountedBy!.Value).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        string? L(Guid? g) => g is { } x && locs.TryGetValue(x, out var n) ? n : null;
        return rows.Select(r => new StocktakeItemRow(r.Id, r.AssetId, r.Tag, r.Name, r.Category, r.IsUnexpected, L(r.ExpectedLocationId), r.Result.ToString(), L(r.FoundLocationId), r.CountedAt,
            r.CountedBy is { } cb && users.TryGetValue(cb, out var un) ? un : null, r.Note, r.Resolution.ToString(), r.ResolutionNote, NeedsResolution(r.Result, r.IsUnexpected) && r.Resolution == StocktakeResolution.None)).ToList();
    }

    // ───────── start / count ─────────
    public async Task<StocktakeSummary> StartAsync(StartStocktake req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var name = (req.Name ?? "").Trim();
        if (name.Length is < 3 or > 120) f["name"] = "Use 3–120 characters.";
        if (req.LocationId is { } l && !await db.Locations.AnyAsync(x => x.Id == l, ct)) f["locationId"] = "Choose an existing location.";
        if (req.CategoryId is { } c && !await db.AssetCategories.AnyAsync(x => x.Id == c, ct)) f["categoryId"] = "Choose an existing category.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (await db.Stocktakes.AnyAsync(s => s.Status == StocktakeStatus.Open, ct)) throw DomainException.Conflict("A count is already open. Close it before starting another.");

        var query = db.Assets.AsNoTracking().Where(a => a.ArchivedAt == null && Countable.Contains(a.Status));
        if (req.LocationId is { } loc)
        {
            var all = await db.Locations.AsNoTracking().Select(x => new { x.Id, x.ParentId }).ToListAsync(ct);
            var inside = Descendants(all.ToDictionary(x => x.Id, x => x.ParentId), loc);
            query = query.Where(a => a.LocationId != null && inside.Contains(a.LocationId.Value));
        }
        if (req.CategoryId is { } cat)
        {
            var all = await db.AssetCategories.AsNoTracking().Select(x => new { x.Id, x.ParentId }).ToListAsync(ct);
            var inside = Descendants(all.ToDictionary(x => x.Id, x => x.ParentId), cat);
            query = query.Where(a => inside.Contains(a.CategoryId));
        }
        var assets = await query.Select(a => new { a.Id, a.LocationId }).Take(MaxAssets + 1).ToListAsync(ct);
        if (assets.Count > MaxAssets) throw DomainException.Validation("That is too many assets for one count.", new Dictionary<string, string> { ["locationId"] = $"Narrow it down to {MaxAssets} assets or fewer (choose a location or category)." });
        if (assets.Count == 0) throw DomainException.Validation("There is nothing to count there.", new Dictionary<string, string> { ["locationId"] = "No active assets match this scope." });

        var s = new Stocktake { Name = name, ScopeLocationId = req.LocationId, ScopeCategoryId = req.CategoryId, StartedAt = clock.UtcNow, StartedBy = actor.UserId };
        db.Stocktakes.Add(s);
        db.StocktakeItems.AddRange(assets.Select(a => new StocktakeItem { StocktakeId = s.Id, AssetId = a.Id, ExpectedLocationId = a.LocationId }));
        audit.Record("stocktake.start", "stocktake", s.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = name, ["expected"] = assets.Count.ToString() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw DomainException.Conflict("A count is already open. Close it before starting another."); }
        return await SummaryAsync(s.Id, ct);
    }

    public async Task<CountResult> CountAsync(Guid id, CountRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var s = await OpenAsync(id, ct);
        var f = new Dictionary<string, string>();
        var tag = ExtractTag(req.Tag);
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if (note is { Length: > 500 }) f["note"] = "Use at most 500 characters.";
        var damaged = false;
        if (!string.IsNullOrWhiteSpace(req.Result))
        {
            if (req.Result.Equals("Damaged", StringComparison.OrdinalIgnoreCase)) damaged = true;
            else if (!req.Result.Equals("Found", StringComparison.OrdinalIgnoreCase)) f["result"] = "Use Found or Damaged.";
        }
        if (damaged && note is null) f["note"] = "Say what is wrong with it.";
        if (req.LocationId is { } lid && !await db.Locations.AnyAsync(x => x.Id == lid, ct)) f["locationId"] = "Choose an existing location.";
        if (tag.Length == 0) f["tag"] = "Scan or type an asset tag.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);

        var asset = await db.Assets.AsNoTracking().Where(a => a.Tag == tag).Select(a => new { a.Id, a.LocationId }).FirstOrDefaultAsync(ct)
            ?? throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["tag"] = $"No asset has the tag {tag}." });
        var item = await db.StocktakeItems.FirstOrDefaultAsync(i => i.StocktakeId == id && i.AssetId == asset.Id, ct);
        var recount = item is { Result: not StocktakeResult.Pending };
        if (item is null) { item = new StocktakeItem { StocktakeId = id, AssetId = asset.Id, IsUnexpected = true, ExpectedLocationId = asset.LocationId }; db.StocktakeItems.Add(item); }
        item.FoundLocationId = req.LocationId;
        item.Result = damaged ? StocktakeResult.Damaged : req.LocationId is { } fl && fl != item.ExpectedLocationId ? StocktakeResult.FoundElsewhere : StocktakeResult.Found;
        item.CountedAt = clock.UtcNow; item.CountedBy = actor.UserId; item.Note = note;
        item.Resolution = StocktakeResolution.None; item.ResolvedAt = null; item.ResolvedBy = null; item.ResolutionNote = null; // a recount starts the judgement again
        audit.Record("stocktake.count", "stocktake", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = tag, ["result"] = item.Result.ToString() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw DomainException.Conflict("That asset was just counted by someone else. Scan it again."); }
        return new CountResult((await RowsAsync(db.StocktakeItems.AsNoTracking().Where(i => i.StocktakeId == id && i.AssetId == asset.Id), ct))[0], recount);
    }

    /// <summary>Everything not counted yet becomes "missing". Counting can still continue afterwards: a later scan turns a missing item back into found.</summary>
    public async Task<int> MarkRemainingMissingAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        await OpenAsync(id, ct);
        var items = await db.StocktakeItems.Where(i => i.StocktakeId == id && i.Result == StocktakeResult.Pending).ToListAsync(ct);
        foreach (var i in items) { i.Result = StocktakeResult.Missing; i.CountedAt = clock.UtcNow; i.CountedBy = actor.UserId; }
        audit.Record("stocktake.finish_counting", "stocktake", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["missing"] = items.Count.ToString() });
        await db.SaveChangesAsync(ct);
        return items.Count;
    }

    // ───────── reconcile / close ─────────
    public async Task ResolveAsync(Guid id, Guid itemId, ResolveRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        await OpenAsync(id, ct);
        var item = await db.StocktakeItems.Include(i => i.Asset).FirstOrDefaultAsync(i => i.Id == itemId && i.StocktakeId == id, ct) ?? throw DomainException.NotFound("Item");
        if (!NeedsResolution(item.Result, item.IsUnexpected)) throw DomainException.Conflict("Nothing needs resolving for this item.");
        if (!Enum.TryParse<StocktakeResolution>(req.Resolution, true, out var res) || res == StocktakeResolution.None)
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["resolution"] = "Choose how to resolve it." });
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if (note is { Length: > 500 }) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["note"] = "Use at most 500 characters." });
        if ((res == StocktakeResolution.Explained || res == StocktakeResolution.MarkedLost) && (note is null || note.Length < 3))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["note"] = "Say why (3–500 characters)." });
        var a = item.Asset ?? throw DomainException.NotFound("Asset");

        await db.InTransactionAsync(async () =>
        {
            switch (res)
            {
                case StocktakeResolution.Corrected:
                    if (item.FoundLocationId is null || item.Result is StocktakeResult.Missing) throw DomainException.Invariant("There is no new location to correct to. Scan it with the location it was found in.");
                    a.LocationId = item.FoundLocationId; a.Version++; a.UpdatedAt = clock.UtcNow; a.UpdatedBy = actor.UserId;
                    db.AssetEvents.Add(new AssetEvent { AssetId = a.Id, Ts = clock.UtcNow, ActorId = actor.UserId, ActorLabel = actor.Email, Type = "location_corrected", Reason = $"Stocktake: {note ?? "found elsewhere"}" });
                    break;
                case StocktakeResolution.MarkedLost:
                    if (item.Result != StocktakeResult.Missing) throw DomainException.Invariant("Only a missing asset can be marked lost.");
                    await custody.TransitionAsync(a.Id, new TransitionRequest("Lost", $"Not found in stocktake: {note}", a.Version), actor, client, ct);
                    break;
                case StocktakeResolution.Maintenance:
                    if (item.Result != StocktakeResult.Damaged) throw DomainException.Invariant("Only a damaged asset can be sent to maintenance.");
                    await custody.TransitionAsync(a.Id, new TransitionRequest("InMaintenance", $"Damaged in stocktake: {item.Note}", a.Version), actor, client, ct);
                    break;
            }
            item.Resolution = res; item.ResolvedAt = clock.UtcNow; item.ResolvedBy = actor.UserId; item.ResolutionNote = note;
            audit.Record("stocktake.resolve", "stocktake", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["tag"] = a.Tag, ["resolution"] = res.ToString() });
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    public async Task CloseAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var s = await OpenAsync(id, ct);
        var pending = await db.StocktakeItems.CountAsync(i => i.StocktakeId == id && i.Result == StocktakeResult.Pending, ct);
        if (pending > 0) throw DomainException.Invariant($"{pending} asset(s) haven't been counted. Scan them or finish counting (the rest become missing).");
        var open = await db.StocktakeItems.CountAsync(i => i.StocktakeId == id && i.Resolution == StocktakeResolution.None
            && (i.Result == StocktakeResult.Missing || i.Result == StocktakeResult.FoundElsewhere || i.Result == StocktakeResult.Damaged || i.IsUnexpected), ct);
        if (open > 0) throw DomainException.Invariant($"{open} difference(s) still need to be resolved.");
        s.Status = StocktakeStatus.Closed; s.ClosedAt = clock.UtcNow; s.ClosedBy = actor.UserId;
        audit.Record("stocktake.close", "stocktake", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task<string> ExportAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var rows = new List<StocktakeItemRow>();
        for (var p = 1; p <= 500; p++) { var page = await ItemsAsync(id, "all", null, p, 100, ct); rows.AddRange(page.Data); if (rows.Count >= page.Total) break; }
        var sb = new StringBuilder("tag,name,category,expected_location,result,found_location,unexpected,resolution,resolution_note,counted_by,counted_at,note\r\n");
        foreach (var r in rows)
            sb.Append(string.Join(',', new[] { r.Tag, r.Name, r.CategoryName, r.ExpectedLocation, r.Result, r.FoundLocation, r.Unexpected ? "yes" : "no", r.Resolution, r.ResolutionNote, r.CountedByName, r.CountedAt?.ToString("u"), r.Note }.Select(AssetImportService.Csv))).Append("\r\n");
        audit.Record("stocktake.export", "stocktake", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["rows"] = rows.Count.ToString() });
        await db.SaveChangesAsync(ct);
        return sb.ToString();
    }

    // ───────── helpers ─────────
    private async Task<Stocktake> OpenAsync(Guid id, CancellationToken ct)
    {
        var s = await db.Stocktakes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Stocktake");
        if (s.Status != StocktakeStatus.Open) throw DomainException.Conflict("This count is closed.");
        return s;
    }

    private static bool NeedsResolution(StocktakeResult r, bool unexpected) => unexpected || r is StocktakeResult.Missing or StocktakeResult.FoundElsewhere or StocktakeResult.Damaged;

    /// <summary>Accepts a bare tag or the label's QR URL (…/a/{tag}).</summary>
    internal static string ExtractTag(string? raw)
    {
        var s = (raw ?? "").Trim();
        var i = s.LastIndexOf("/a/", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) s = s[(i + 3)..];
        var cut = s.IndexOfAny(['?', '#', '/']);
        if (cut >= 0) s = s[..cut];
        return Uri.UnescapeDataString(s).Trim().ToUpperInvariant();
    }

    private static HashSet<Guid> Descendants(IReadOnlyDictionary<Guid, Guid?> parents, Guid root)
    {
        var set = new HashSet<Guid> { root }; var grew = true;
        while (grew) { grew = false; foreach (var (id, parent) in parents) if (parent is { } p && set.Contains(p) && set.Add(id)) grew = true; }
        return set;
    }
}
