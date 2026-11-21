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

public sealed record SaveStockItem(string? Code, string? Name, string? Group, string? Unit, decimal? MinQty, string? Notes, int? Version);
public sealed record ReceiveStock(Guid? ItemId, Guid? LocationId, decimal? Qty, decimal? UnitCost, string? Reference, string? Note);
public sealed record IssueStock(Guid? ItemId, Guid? LocationId, decimal? Qty, Guid? ToUserId, Guid? CostCenterId, string? Note);
public sealed record TransferStock(Guid? ItemId, Guid? FromLocationId, Guid? ToLocationId, decimal? Qty, string? Note);
public sealed record AdjustStock(Guid? ItemId, Guid? LocationId, decimal? CountedQty, string? Reason);

public sealed record StockItemRow(Guid Id, string Code, string Name, string Group, string Unit, decimal MinQty, decimal OnHand, bool Low, int Locations, bool Archived, int Version, string Currency,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? AvgCost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Value = null);
public sealed record StockBalanceRow(Guid LocationId, string LocationName, decimal Qty);
public sealed record StockMovementRow(Guid Id, DateTimeOffset Ts, string Kind, decimal Qty, decimal BalanceAfter, Guid LocationId, string LocationName, string? Reference, Guid? IssuedToUserId, string? IssuedToName,
    string? CostCenterName, string? Note, string ActorLabel, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? Cost = null);
public sealed record StockItemDetail(StockItemRow Item, string? Notes, List<StockBalanceRow> Balances, List<StockMovementRow> Movements);
public sealed record StockSummary(int Items, int Low, List<string> Groups,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CostItem>? Value = null);
public sealed record MyStockIssue(Guid Id, DateTimeOffset Ts, string Code, string Name, string Group, string Unit, decimal Qty, string LocationName, string? Note);

/// <summary>
/// Consumables kept in stock (docs/asset-management/09-feature-notes.md, "Stok ATK &amp; APD"): stationery, protective equipment, mess and cleaning supplies.
/// Quantities are kept per location and change only through movements (receive, issue to a person or a cost center, transfer, adjust after a count),
/// one item at a time (the item row is locked), and never below zero. Cost is a moving average from priced receipts and is only shown with <c>assets.view_cost</c>.
/// Permissions reuse the asset ones: view with <c>assets.read</c>, items with <c>asset_master.manage</c>, receive/issue/transfer with <c>assets.assign</c>,
/// corrections with <c>stocktake.manage</c>.
/// </summary>
public sealed class StockService(IAppDb db, IClock clock, AuditWriter audit, AuthorizationService authz, ITenantContext tenant, AssetNotifier notify)
{
    public const decimal MaxQty = 1_000_000m;

    // ───────── reads ─────────
    public async Task<PagedResult<StockItemRow>> ListAsync(string? q, string? group, bool lowOnly, bool archived, int page, int pageSize, SessionPrincipal actor, CancellationToken ct = default)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.StockItems.AsNoTracking().Where(i => archived ? i.ArchivedAt != null : i.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(group)) { var g = group.Trim().ToLower(); query = query.Where(i => i.Group.ToLower() == g); }
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim().ToLower(); query = query.Where(i => i.Code.ToLower().Contains(t) || i.Name.ToLower().Contains(t)); }
        var withQty = query.Select(i => new { i, OnHand = db.StockBalances.Where(b => b.ItemId == i.Id).Sum(b => (decimal?)b.Qty) ?? 0m, Locs = db.StockBalances.Count(b => b.ItemId == i.Id && b.Qty > 0) });
        if (lowOnly) withQty = withQty.Where(x => x.OnHand < x.i.MinQty);
        var total = await withQty.CountAsync(ct);
        var rows = await withQty.OrderBy(x => x.i.Group).ThenBy(x => x.i.Name).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var canCost = await CanSeeCostAsync(actor, ct);
        return new PagedResult<StockItemRow>([.. rows.Select(x => Row(x.i, x.OnHand, x.Locs, canCost))], page, pageSize, total);
    }

    public async Task<StockItemDetail> GetAsync(Guid id, SessionPrincipal actor, CancellationToken ct = default)
    {
        var i = await db.StockItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Item");
        var canCost = await CanSeeCostAsync(actor, ct);
        var balances = await db.StockBalances.AsNoTracking().Where(b => b.ItemId == id && b.Qty > 0).OrderBy(b => b.Location!.Name)
            .Select(b => new StockBalanceRow(b.LocationId, b.Location!.Name, b.Qty)).ToListAsync(ct);
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.ItemId == id).OrderByDescending(m => m.Ts).ThenByDescending(m => m.Id).Take(200)
            .Select(m => new StockMovementRow(m.Id, m.Ts, m.Kind.ToString(), m.Qty, m.BalanceAfter, m.LocationId, m.Location!.Name, m.Reference, m.IssuedToUserId, m.IssuedTo != null ? m.IssuedTo.Name : null,
                m.CostCenter != null ? m.CostCenter.Name : null, m.Note, m.ActorLabel, canCost ? m.Cost : null)).ToListAsync(ct);
        var onHand = balances.Sum(b => b.Qty);
        return new StockItemDetail(Row(i, onHand, balances.Count, canCost), i.Notes, balances, moves);
    }

    public async Task<StockSummary> SummaryAsync(SessionPrincipal actor, CancellationToken ct = default)
    {
        var live = db.StockItems.AsNoTracking().Where(i => i.ArchivedAt == null);
        var items = await live.CountAsync(ct);
        var low = await live.CountAsync(i => (db.StockBalances.Where(b => b.ItemId == i.Id).Sum(b => (decimal?)b.Qty) ?? 0m) < i.MinQty, ct);
        var groups = await live.Select(i => i.Group).Distinct().OrderBy(g => g).ToListAsync(ct);
        List<CostItem>? value = null;
        if (await CanSeeCostAsync(actor, ct))
            value = (await live.Select(i => new { i.Currency, V = (db.StockBalances.Where(b => b.ItemId == i.Id).Sum(b => (decimal?)b.Qty) ?? 0m) * i.AvgCost }).ToListAsync(ct))
                .GroupBy(x => x.Currency).Select(g => new CostItem(g.Key, Math.Round(g.Sum(x => x.V), 2))).OrderBy(c => c.Currency).ToList();
        return new StockSummary(items, low, groups, value);
    }

    /// <summary>What was handed to the signed-in person (their APD and supplies), newest first. No permission needed beyond being signed in; never shows cost.</summary>
    public async Task<List<MyStockIssue>> MineAsync(SessionPrincipal actor, CancellationToken ct = default)
        => await db.StockMovements.AsNoTracking().Where(m => m.IssuedToUserId == actor.UserId && m.Kind == StockMovementKind.Issue).OrderByDescending(m => m.Ts).Take(100)
            .Select(m => new MyStockIssue(m.Id, m.Ts, m.Item!.Code, m.Item.Name, m.Item.Group, m.Item.Unit, -m.Qty, m.Location!.Name, m.Note)).ToListAsync(ct);

    // ───────── items ─────────
    public async Task<StockItemDetail> CreateItemAsync(SaveStockItem req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var v = ValidateItem(req);
        if (await db.StockItems.AnyAsync(i => i.Code == v.Code, ct)) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["code"] = "Another item already uses this code." });
        var i = new StockItem { Code = v.Code, Name = v.Name, Group = v.Group, Unit = v.Unit, MinQty = v.Min, Notes = v.Notes, CreatedAt = clock.UtcNow, CreatedBy = actor.UserId };
        db.StockItems.Add(i);
        audit.Record("stock.item_create", "stock_item", i.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["code"] = i.Code });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["code"] = "Another item already uses this code." }); }
        return await GetAsync(i.Id, actor, ct);
    }

    public async Task<StockItemDetail> UpdateItemAsync(Guid id, SaveStockItem req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var i = await db.StockItems.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Item");
        AssetMasterService.CheckVersion(i.Version, req.Version);
        var v = ValidateItem(req);
        if (v.Code != i.Code && await db.StockItems.AnyAsync(x => x.Code == v.Code && x.Id != id, ct)) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["code"] = "Another item already uses this code." });
        i.Code = v.Code; i.Name = v.Name; i.Group = v.Group; i.Unit = v.Unit; i.MinQty = v.Min; i.Notes = v.Notes; i.Version++;
        var onHand = await OnHandAsync(id, ct);
        if (onHand >= i.MinQty) i.LowSince = null; // a lower reorder level can end the low state; a higher one is noticed at the next movement
        audit.Record("stock.item_update", "stock_item", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["code"] = i.Code });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        return await GetAsync(id, actor, ct);
    }

    public async Task ArchiveItemAsync(Guid id, bool archive, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var i = await db.StockItems.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Item");
        if (archive == (i.ArchivedAt is not null)) return;
        if (archive && await OnHandAsync(id, ct) > 0) throw DomainException.Invariant("Only an item with nothing left in stock can be archived. Issue or adjust the rest first.");
        i.ArchivedAt = archive ? clock.UtcNow : null; i.Version++;
        audit.Record(archive ? "stock.item_archive" : "stock.item_restore", "stock_item", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["code"] = i.Code });
        await db.SaveChangesAsync(ct);
    }

    // ───────── movements ─────────
    public async Task<StockItemDetail> ReceiveAsync(ReceiveStock req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var qty = Qty(req.Qty, "qty", f); var reference = Clean(req.Reference, 80, "reference", f); var note = Clean(req.Note, 500, "note", f);
        if (req.UnitCost is < 0 or > 9_999_999_999m) f["unitCost"] = "Enter a price of zero or more.";
        if (f.Count > 0) throw Invalid(f);
        var canCost = await CanSeeCostAsync(actor, ct);
        var price = canCost ? req.UnitCost : null; // someone who can't see costs can't set them either
        await MoveAsync(req.ItemId, async (item, total) =>
        {
            var loc = await LocationAsync(req.LocationId, "locationId", ct);
            var bal = await BalanceAsync(item.Id, loc, ct);
            decimal cost;
            if (price is { } p)
            {
                item.AvgCost = total + qty == 0 ? p : decimal.Round((total * item.AvgCost + qty * p) / (total + qty), 4);
                cost = decimal.Round(qty * p, 2);
            }
            else cost = decimal.Round(qty * item.AvgCost, 2);
            bal.Qty += qty;
            Add(item, loc, StockMovementKind.Receipt, qty, bal.Qty, cost, actor, reference: reference, note: note);
            audit.Record("stock.receive", "stock_item", item.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["code"] = item.Code, ["qty"] = qty.ToString("0.##") });
            return total + qty;
        }, ct);
        return await GetAsync(req.ItemId!.Value, actor, ct);
    }

    public async Task<StockItemDetail> IssueAsync(IssueStock req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var qty = Qty(req.Qty, "qty", f); var note = Clean(req.Note, 500, "note", f);
        if (req.ToUserId is null && req.CostCenterId is null) f["toUserId"] = "Say who receives it, or which cost center it is charged to.";
        if (f.Count > 0) throw Invalid(f);
        if (req.ToUserId is { } who && !await db.Users.AnyAsync(u => u.Id == who && u.Status == UserStatus.Active, ct)) throw Invalid(new() { ["toUserId"] = "Choose an active person." });
        if (req.CostCenterId is { } cc && !await db.CostCenters.AnyAsync(c => c.Id == cc && c.ArchivedAt == null, ct)) throw Invalid(new() { ["costCenterId"] = "Choose an active cost center." });
        await MoveAsync(req.ItemId, async (item, total) =>
        {
            var loc = await LocationAsync(req.LocationId, "locationId", ct);
            var bal = await BalanceAsync(item.Id, loc, ct);
            if (qty > bal.Qty) throw Invalid(new() { ["qty"] = $"Only {bal.Qty:0.##} {item.Unit} left at this location." });
            bal.Qty -= qty;
            Add(item, loc, StockMovementKind.Issue, -qty, bal.Qty, decimal.Round(qty * item.AvgCost, 2), actor, toUser: req.ToUserId, costCenter: req.CostCenterId, note: note);
            audit.Record("stock.issue", "stock_item", item.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email,
                new Dictionary<string, string> { ["code"] = item.Code, ["qty"] = qty.ToString("0.##"), ["to"] = req.ToUserId?.ToString() ?? "", ["costCenter"] = req.CostCenterId?.ToString() ?? "" });
            return total - qty;
        }, ct);
        return await GetAsync(req.ItemId!.Value, actor, ct);
    }

    public async Task<StockItemDetail> TransferAsync(TransferStock req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var qty = Qty(req.Qty, "qty", f); var note = Clean(req.Note, 500, "note", f);
        if (req.FromLocationId is not null && req.FromLocationId == req.ToLocationId) f["toLocationId"] = "Choose a different location.";
        if (f.Count > 0) throw Invalid(f);
        await MoveAsync(req.ItemId, async (item, total) =>
        {
            var from = await LocationAsync(req.FromLocationId, "fromLocationId", ct, allowArchived: true);
            var to = await LocationAsync(req.ToLocationId, "toLocationId", ct);
            var a = await BalanceAsync(item.Id, from, ct); var b = await BalanceAsync(item.Id, to, ct);
            if (qty > a.Qty) throw Invalid(new() { ["qty"] = $"Only {a.Qty:0.##} {item.Unit} left at this location." });
            a.Qty -= qty; b.Qty += qty;
            var link = Guid.CreateVersion7(); var cost = decimal.Round(qty * item.AvgCost, 2);
            Add(item, from, StockMovementKind.TransferOut, -qty, a.Qty, cost, actor, transfer: link, note: note);
            Add(item, to, StockMovementKind.TransferIn, qty, b.Qty, cost, actor, transfer: link, note: note);
            audit.Record("stock.transfer", "stock_item", item.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email,
                new Dictionary<string, string> { ["code"] = item.Code, ["qty"] = qty.ToString("0.##"), ["from"] = from.ToString(), ["to"] = to.ToString() });
            return total;
        }, ct);
        return await GetAsync(req.ItemId!.Value, actor, ct);
    }

    /// <summary>Sets a location's quantity to what was counted. The difference becomes a movement with the reason, so the ledger always adds up.</summary>
    public async Task<StockItemDetail> AdjustAsync(AdjustStock req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var f = new Dictionary<string, string>();
        var reason = (req.Reason ?? "").Trim();
        if (req.CountedQty is null or < 0 or > MaxQty) f["countedQty"] = "Enter the quantity counted: 0 or more.";
        else if (decimal.Round(req.CountedQty.Value, 2) != req.CountedQty.Value) f["countedQty"] = "Use at most two decimal places.";
        if (reason.Length is < 3 or > 500) f["reason"] = "Say why (3–500 characters).";
        if (f.Count > 0) throw Invalid(f);
        await MoveAsync(req.ItemId, async (item, total) =>
        {
            var loc = await LocationAsync(req.LocationId, "locationId", ct, allowArchived: true);
            var bal = await BalanceAsync(item.Id, loc, ct);
            var diff = req.CountedQty!.Value - bal.Qty;
            if (diff == 0) throw Invalid(new() { ["countedQty"] = "That is already the quantity on record." });
            bal.Qty = req.CountedQty.Value;
            Add(item, loc, StockMovementKind.Adjustment, diff, bal.Qty, decimal.Round(Math.Abs(diff) * item.AvgCost, 2), actor, note: reason);
            audit.Record("stock.adjust", "stock_item", item.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email,
                new Dictionary<string, string> { ["code"] = item.Code, ["difference"] = diff.ToString("0.##"), ["reason"] = reason });
            return total + diff;
        }, ct);
        return await GetAsync(req.ItemId!.Value, actor, ct);
    }

    // ───────── helpers ─────────
    /// <summary>
    /// Runs one change to an item's stock inside a transaction that holds the item row, so two movements on the same item never interleave.
    /// The change returns the new total; crossing below the reorder level sends one low-stock note, getting back above it clears the flag.
    /// </summary>
    private async Task MoveAsync(Guid? itemId, Func<StockItem, decimal, Task<decimal>> change, CancellationToken ct)
    {
        if (itemId is not { } id) throw Invalid(new() { ["itemId"] = "Choose the item." });
        await db.InTransactionAsync(async () =>
        {
            await db.ExecuteSqlAsync($"SELECT id FROM stock_items WHERE id = {id} FOR UPDATE", ct);
            var item = await db.StockItems.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Item");
            if (item.ArchivedAt is not null) throw DomainException.Invariant("This item is archived. Restore it first.");
            var total = await OnHandAsync(id, ct);
            var after = await change(item, total);
            if (after < item.MinQty && item.LowSince is null)
            {
                item.LowSince = clock.UtcNow;
                await notify.LowStockAsync(item.Code, item.Name, after, item.MinQty, item.Unit, item.Id, ct);
            }
            else if (after >= item.MinQty) item.LowSince = null;
            await db.SaveChangesAsync(ct);
            return 0;
        }, ct);
    }

    private async Task<StockBalance> BalanceAsync(Guid itemId, Guid locationId, CancellationToken ct)
    {
        var b = db.StockBalances.Local.FirstOrDefault(x => x.ItemId == itemId && x.LocationId == locationId)
            ?? await db.StockBalances.FirstOrDefaultAsync(x => x.ItemId == itemId && x.LocationId == locationId, ct);
        if (b is null) { b = new StockBalance { ItemId = itemId, LocationId = locationId, Qty = 0 }; db.StockBalances.Add(b); }
        return b;
    }

    private async Task<Guid> LocationAsync(Guid? id, string field, CancellationToken ct, bool allowArchived = false)
    {
        if (id is { } l && await db.Locations.AnyAsync(x => x.Id == l && (allowArchived || x.ArchivedAt == null), ct)) return l;
        throw Invalid(new() { [field] = "Choose an active location." });
    }

    private void Add(StockItem item, Guid location, StockMovementKind kind, decimal qty, decimal after, decimal cost, SessionPrincipal actor,
        string? reference = null, Guid? toUser = null, Guid? costCenter = null, Guid? transfer = null, string? note = null)
        => db.StockMovements.Add(new StockMovement
        {
            ItemId = item.Id, LocationId = location, Kind = kind, Qty = qty, BalanceAfter = after, Cost = cost, Currency = item.Currency, Reference = reference, IssuedToUserId = toUser,
            CostCenterId = costCenter, TransferId = transfer, Note = note, Ts = clock.UtcNow, CreatedBy = actor.UserId, ActorLabel = actor.Email,
        });

    private async Task<decimal> OnHandAsync(Guid itemId, CancellationToken ct) => await db.StockBalances.Where(b => b.ItemId == itemId).SumAsync(b => (decimal?)b.Qty, ct) ?? 0m;

    private async Task<bool> CanSeeCostAsync(SessionPrincipal actor, CancellationToken ct) => (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsViewCost);

    private static StockItemRow Row(StockItem i, decimal onHand, int locs, bool canCost)
        => new(i.Id, i.Code, i.Name, i.Group, i.Unit, i.MinQty, onHand, onHand < i.MinQty, locs, i.ArchivedAt is not null, i.Version, i.Currency,
            canCost ? decimal.Round(i.AvgCost, 2) : null, canCost ? decimal.Round(onHand * i.AvgCost, 2) : null);

    private sealed record ValidItem(string Code, string Name, string Group, string Unit, decimal Min, string? Notes);

    private static ValidItem ValidateItem(SaveStockItem req)
    {
        var f = new Dictionary<string, string>();
        var code = (req.Code ?? "").Trim().ToUpperInvariant(); var name = (req.Name ?? "").Trim(); var group = (req.Group ?? "").Trim(); var unit = (req.Unit ?? "").Trim();
        if (code.Length is < 2 or > 30 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) f["code"] = "Use 2–30 letters, digits, dashes or dots.";
        if (name.Length is < 2 or > 200) f["name"] = "Use 2–200 characters.";
        if (group.Length is < 2 or > 60) f["group"] = "Use 2–60 characters (e.g. ATK, APD, Mess).";
        if (unit.Length is < 1 or > 20) f["unit"] = "Say the unit (e.g. pcs, box, pair).";
        if (req.MinQty is < 0 or > MaxQty) f["minQty"] = "Use 0 or more.";
        var notes = Clean(req.Notes, 1000, "notes", f);
        if (f.Count > 0) throw Invalid(f);
        return new ValidItem(code, name, group, unit, req.MinQty ?? 0, notes);
    }

    private static decimal Qty(decimal? q, string field, Dictionary<string, string> f)
    {
        if (q is null or <= 0 or > MaxQty) { f[field] = "Enter a quantity above 0."; return 0; }
        if (decimal.Round(q.Value, 2) != q.Value) { f[field] = "Use at most two decimal places."; return 0; }
        return q.Value;
    }

    private static string? Clean(string? s, int max, string field, Dictionary<string, string> f)
    {
        var v = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v is not null && v.Length > max) f[field] = $"Use at most {max} characters.";
        return v;
    }

    private static DomainException Invalid(Dictionary<string, string> f) => DomainException.Validation("Please correct the highlighted fields.", f);
}
