using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Assets;

public sealed record CustomFieldDef(string Key, string Label, string Type, bool Required, string[]? Options);

public sealed record CategoryDto(Guid Id, Guid? ParentId, string Name, string CodePrefix, int? DefaultUsefulLifeMonths, bool RequiresMaintenance,
    List<CustomFieldDef> CustomFields, bool Archived, int Version, int AssetCount);
public sealed record SaveCategory(string? Name, string? CodePrefix, Guid? ParentId, int? DefaultUsefulLifeMonths, bool RequiresMaintenance, List<CustomFieldDef>? CustomFields, int? Version);

public sealed record LocationDto(Guid Id, Guid? ParentId, string Code, string Name, string? Type, bool Archived, int Version, int AssetCount);
public sealed record SaveLocation(string? Code, string? Name, string? Type, Guid? ParentId, int? Version);

public sealed record CostCenterDto(Guid Id, string Code, string Name, bool Archived, int Version, int AssetCount);
public sealed record SaveCostCenter(string? Code, string? Name, int? Version);

public sealed record ArchiveRequest(string? Reason);

/// <summary>PRD MST-001…003: categories (with custom fields), locations and cost centers. Everything is per organisation (tenant query filter) and audited.</summary>
public sealed class AssetMasterService(IAppDb db, IClock clock, AuditWriter audit)
{
    public const int MaxDepth = 6, MaxCustomFields = 20;
    private static readonly Regex Prefix = new("^[A-Z0-9]{2,6}$", RegexOptions.Compiled);
    private static readonly Regex Key = new("^[a-z][a-z0-9_]{1,39}$", RegexOptions.Compiled);
    private static readonly HashSet<string> FieldTypes = ["text", "number", "date", "select", "bool"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ───────── categories ─────────
    public async Task<List<CategoryDto>> CategoriesAsync(bool includeArchived, CancellationToken ct = default)
    {
        var rows = await db.AssetCategories.AsNoTracking().Where(c => includeArchived || c.ArchivedAt == null).OrderBy(c => c.Name).ToListAsync(ct);
        var counts = await db.Assets.AsNoTracking().GroupBy(a => a.CategoryId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return rows.Select(c => ToDto(c, counts.GetValueOrDefault(c.Id))).ToList();
    }

    public async Task<CategoryDto> CreateCategoryAsync(SaveCategory req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var (name, prefix, fields) = await ValidateCategoryAsync(req, null, ct);
        var c = new AssetCategory { Name = name, CodePrefix = prefix, ParentId = req.ParentId, DefaultUsefulLifeMonths = req.DefaultUsefulLifeMonths, RequiresMaintenance = req.RequiresMaintenance,
            CustomFieldDefsJson = JsonSerializer.Serialize(fields, Json), CreatedAt = clock.UtcNow };
        db.AssetCategories.Add(c);
        audit.Record("asset_category.create", "asset_category", c.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = name, ["prefix"] = prefix });
        await SaveUniqueAsync(() => db.SaveChangesAsync(ct), "A category with this code prefix already exists.");
        return ToDto(c, 0);
    }

    public async Task<CategoryDto> UpdateCategoryAsync(Guid id, SaveCategory req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var c = await db.AssetCategories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Category");
        if (c.ArchivedAt is not null) throw DomainException.Invariant("Archived categories can't be edited. Restore it first.");
        CheckVersion(c.Version, req.Version);
        var (name, prefix, fields) = await ValidateCategoryAsync(req, c, ct);
        var used = await db.Assets.AnyAsync(a => a.CategoryId == id, ct);
        if (used && prefix != c.CodePrefix) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["codePrefix"] = "The prefix can't change once assets use this category." });
        var diff = new List<AuditDiff>();
        if (c.Name != name) diff.Add(new("name", c.Name, name));
        if (c.CodePrefix != prefix) diff.Add(new("codePrefix", c.CodePrefix, prefix));
        if (c.ParentId != req.ParentId) diff.Add(new("parentId", c.ParentId?.ToString() ?? "", req.ParentId?.ToString() ?? ""));
        c.Name = name; c.CodePrefix = prefix; c.ParentId = req.ParentId; c.DefaultUsefulLifeMonths = req.DefaultUsefulLifeMonths; c.RequiresMaintenance = req.RequiresMaintenance;
        c.CustomFieldDefsJson = JsonSerializer.Serialize(fields, Json); c.Version++;
        audit.Record("asset_category.update", "asset_category", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, diff: diff);
        await SaveUniqueAsync(() => db.SaveChangesAsync(ct), "A category with this code prefix already exists.");
        return ToDto(c, await db.Assets.CountAsync(a => a.CategoryId == id, ct));
    }

    public async Task SetCategoryArchivedAsync(Guid id, bool archive, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var c = await db.AssetCategories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Category");
        if (archive)
        {
            if (c.ArchivedAt is not null) return;
            if (await db.Assets.AnyAsync(a => a.CategoryId == id && a.ArchivedAt == null, ct)) throw DomainException.Invariant("This category still has active assets. Move or archive them first.");
            if (await db.AssetCategories.AnyAsync(x => x.ParentId == id && x.ArchivedAt == null, ct)) throw DomainException.Invariant("This category still has sub-categories.");
            c.ArchivedAt = clock.UtcNow;
        }
        else
        {
            if (c.ArchivedAt is null) return;
            if (await db.AssetCategories.AnyAsync(x => x.Id != id && x.CodePrefix == c.CodePrefix && x.ArchivedAt == null, ct)) throw DomainException.Conflict("Another active category already uses this prefix.");
            c.ArchivedAt = null;
        }
        c.Version++;
        audit.Record(archive ? "asset_category.archive" : "asset_category.restore", "asset_category", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await SaveUniqueAsync(() => db.SaveChangesAsync(ct), "Another active category already uses this prefix.");
    }

    private async Task<(string Name, string Prefix, List<CustomFieldDef> Fields)> ValidateCategoryAsync(SaveCategory req, AssetCategory? current, CancellationToken ct)
    {
        var f = new Dictionary<string, string>();
        var name = (req.Name ?? "").Trim();
        var prefix = (req.CodePrefix ?? "").Trim().ToUpperInvariant();
        if (name.Length is < 2 or > 120) f["name"] = "Use 2–120 characters.";
        if (!Prefix.IsMatch(prefix)) f["codePrefix"] = "Use 2–6 letters or digits (A–Z, 0–9).";
        if (req.DefaultUsefulLifeMonths is < 1 or > 1200) f["defaultUsefulLifeMonths"] = "Use 1–1200 months.";
        var fields = NormalizeFields(req.CustomFields, f);
        if (req.ParentId is { } pid)
        {
            var all = await db.AssetCategories.AsNoTracking().Select(c => new { c.Id, c.ParentId, c.ArchivedAt }).ToListAsync(ct);
            var map = all.ToDictionary(c => c.Id);
            if (!map.TryGetValue(pid, out var parent) || parent.ArchivedAt is not null) f["parentId"] = "Choose an existing parent category.";
            else if (current is not null && Reaches(map.ToDictionary(k => k.Key, k => k.Value.ParentId), pid, current.Id)) f["parentId"] = "A category can't sit under itself or its own sub-category.";
            else if (Depth(map.ToDictionary(k => k.Key, k => k.Value.ParentId), pid) + 1 > MaxDepth) f["parentId"] = $"Categories can be at most {MaxDepth} levels deep.";
        }
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (await db.AssetCategories.AnyAsync(c => c.CodePrefix == prefix && c.ArchivedAt == null && (current == null || c.Id != current.Id), ct))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["codePrefix"] = "Another category already uses this prefix." });
        return (name, prefix, fields);
    }

    private static List<CustomFieldDef> NormalizeFields(List<CustomFieldDef>? defs, Dictionary<string, string> errors)
    {
        var list = new List<CustomFieldDef>();
        if (defs is null) return list;
        if (defs.Count > MaxCustomFields) { errors["customFields"] = $"Use at most {MaxCustomFields} custom fields."; return list; }
        var seen = new HashSet<string>();
        foreach (var d in defs)
        {
            var key = (d.Key ?? "").Trim(); var label = (d.Label ?? "").Trim(); var type = (d.Type ?? "").Trim().ToLowerInvariant();
            if (!Key.IsMatch(key)) { errors["customFields"] = $"Field key '{key}' must be lower-case letters, digits or '_' and start with a letter."; break; }
            if (!seen.Add(key)) { errors["customFields"] = $"Field key '{key}' is used twice."; break; }
            if (label.Length is < 1 or > 80) { errors["customFields"] = $"Field '{key}' needs a label (1–80 characters)."; break; }
            if (!FieldTypes.Contains(type)) { errors["customFields"] = $"Field '{key}' has an unknown type."; break; }
            string[]? options = null;
            if (type == "select")
            {
                options = (d.Options ?? []).Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToArray();
                if (options.Length is < 1 or > 50 || options.Any(o => o.Length > 80)) { errors["customFields"] = $"Field '{key}' needs 1–50 options (each up to 80 characters)."; break; }
            }
            list.Add(new CustomFieldDef(key, label, type, d.Required, options));
        }
        return list;
    }

    // ───────── locations ─────────
    public async Task<List<LocationDto>> LocationsAsync(bool includeArchived, CancellationToken ct = default)
    {
        var rows = await db.Locations.AsNoTracking().Where(l => includeArchived || l.ArchivedAt == null).OrderBy(l => l.Code).ToListAsync(ct);
        var counts = await db.Assets.AsNoTracking().Where(a => a.LocationId != null).GroupBy(a => a.LocationId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return rows.Select(l => new LocationDto(l.Id, l.ParentId, l.Code, l.Name, l.Type, l.ArchivedAt != null, l.Version, counts.GetValueOrDefault(l.Id))).ToList();
    }

    public async Task<LocationDto> CreateLocationAsync(SaveLocation req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var (code, name, type) = await ValidateLocationAsync(req, null, ct);
        var l = new Location { Code = code, Name = name, Type = type, ParentId = req.ParentId, CreatedAt = clock.UtcNow };
        db.Locations.Add(l);
        audit.Record("location.create", "location", l.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["code"] = code, ["name"] = name });
        await SaveUniqueAsync(() => db.SaveChangesAsync(ct), "A location with this code already exists.");
        return new LocationDto(l.Id, l.ParentId, l.Code, l.Name, l.Type, false, l.Version, 0);
    }

    public async Task<LocationDto> UpdateLocationAsync(Guid id, SaveLocation req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var l = await db.Locations.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Location");
        if (l.ArchivedAt is not null) throw DomainException.Invariant("Archived locations can't be edited. Restore it first.");
        CheckVersion(l.Version, req.Version);
        var (code, name, type) = await ValidateLocationAsync(req, l, ct);
        var diff = new List<AuditDiff>();
        if (l.Code != code) diff.Add(new("code", l.Code, code));
        if (l.Name != name) diff.Add(new("name", l.Name, name));
        if (l.ParentId != req.ParentId) diff.Add(new("parentId", l.ParentId?.ToString() ?? "", req.ParentId?.ToString() ?? ""));
        l.Code = code; l.Name = name; l.Type = type; l.ParentId = req.ParentId; l.Version++;
        audit.Record("location.update", "location", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, diff: diff);
        await SaveUniqueAsync(() => db.SaveChangesAsync(ct), "A location with this code already exists.");
        return new LocationDto(l.Id, l.ParentId, l.Code, l.Name, l.Type, false, l.Version, await db.Assets.CountAsync(a => a.LocationId == id, ct));
    }

    public async Task SetLocationArchivedAsync(Guid id, bool archive, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var l = await db.Locations.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Location");
        if (archive)
        {
            if (l.ArchivedAt is not null) return;
            if (await db.Assets.AnyAsync(a => a.LocationId == id && a.ArchivedAt == null, ct)) throw DomainException.Invariant("Assets are still at this location. Move them first.");
            if (await db.Locations.AnyAsync(x => x.ParentId == id && x.ArchivedAt == null, ct)) throw DomainException.Invariant("This location still has sub-locations.");
            l.ArchivedAt = clock.UtcNow;
        }
        else l.ArchivedAt = null;
        l.Version++;
        audit.Record(archive ? "location.archive" : "location.restore", "location", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    private async Task<(string Code, string Name, string? Type)> ValidateLocationAsync(SaveLocation req, Location? current, CancellationToken ct)
    {
        var f = new Dictionary<string, string>();
        var code = (req.Code ?? "").Trim().ToUpperInvariant(); var name = (req.Name ?? "").Trim(); var type = string.IsNullOrWhiteSpace(req.Type) ? null : req.Type.Trim();
        if (!Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9._-]{0,39}$")) f["code"] = "Use letters, digits, '.', '_' or '-' (up to 40 characters).";
        if (name.Length is < 2 or > 160) f["name"] = "Use 2–160 characters.";
        if (type is { Length: > 40 }) f["type"] = "Use at most 40 characters.";
        if (req.ParentId is { } pid)
        {
            var all = await db.Locations.AsNoTracking().Select(x => new { x.Id, x.ParentId, x.ArchivedAt }).ToListAsync(ct);
            var parents = all.ToDictionary(x => x.Id, x => x.ParentId);
            var parent = all.FirstOrDefault(x => x.Id == pid);
            if (parent is null || parent.ArchivedAt is not null) f["parentId"] = "Choose an existing parent location.";
            else if (current is not null && Reaches(parents, pid, current.Id)) f["parentId"] = "A location can't sit under itself or its own sub-location.";
            else if (Depth(parents, pid) + 1 > MaxDepth) f["parentId"] = $"Locations can be at most {MaxDepth} levels deep.";
        }
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (await db.Locations.AnyAsync(x => x.Code == code && (current == null || x.Id != current.Id), ct))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["code"] = "Another location already uses this code." });
        return (code, name, type);
    }

    // ───────── cost centers ─────────
    public async Task<List<CostCenterDto>> CostCentersAsync(bool includeArchived, CancellationToken ct = default)
    {
        var rows = await db.CostCenters.AsNoTracking().Where(c => includeArchived || c.ArchivedAt == null).OrderBy(c => c.Code).ToListAsync(ct);
        var counts = await db.Assets.AsNoTracking().Where(a => a.CostCenterId != null).GroupBy(a => a.CostCenterId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return rows.Select(c => new CostCenterDto(c.Id, c.Code, c.Name, c.ArchivedAt != null, c.Version, counts.GetValueOrDefault(c.Id))).ToList();
    }

    public async Task<CostCenterDto> CreateCostCenterAsync(SaveCostCenter req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var (code, name) = await ValidateCostCenterAsync(req, null, ct);
        var c = new CostCenter { Code = code, Name = name, CreatedAt = clock.UtcNow };
        db.CostCenters.Add(c);
        audit.Record("cost_center.create", "cost_center", c.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["code"] = code, ["name"] = name });
        await SaveUniqueAsync(() => db.SaveChangesAsync(ct), "A cost center with this code already exists.");
        return new CostCenterDto(c.Id, c.Code, c.Name, false, c.Version, 0);
    }

    public async Task<CostCenterDto> UpdateCostCenterAsync(Guid id, SaveCostCenter req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var c = await db.CostCenters.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Cost center");
        if (c.ArchivedAt is not null) throw DomainException.Invariant("Archived cost centers can't be edited. Restore it first.");
        CheckVersion(c.Version, req.Version);
        var (code, name) = await ValidateCostCenterAsync(req, c, ct);
        var diff = new List<AuditDiff>();
        if (c.Code != code) diff.Add(new("code", c.Code, code));
        if (c.Name != name) diff.Add(new("name", c.Name, name));
        c.Code = code; c.Name = name; c.Version++;
        audit.Record("cost_center.update", "cost_center", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, diff: diff);
        await SaveUniqueAsync(() => db.SaveChangesAsync(ct), "A cost center with this code already exists.");
        return new CostCenterDto(c.Id, c.Code, c.Name, false, c.Version, await db.Assets.CountAsync(a => a.CostCenterId == id, ct));
    }

    public async Task SetCostCenterArchivedAsync(Guid id, bool archive, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var c = await db.CostCenters.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Cost center");
        if (archive)
        {
            if (c.ArchivedAt is not null) return;
            if (await db.Assets.AnyAsync(a => a.CostCenterId == id && a.ArchivedAt == null, ct)) throw DomainException.Invariant("Assets still use this cost center. Move them first.");
            c.ArchivedAt = clock.UtcNow;
        }
        else c.ArchivedAt = null;
        c.Version++;
        audit.Record(archive ? "cost_center.archive" : "cost_center.restore", "cost_center", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    private async Task<(string Code, string Name)> ValidateCostCenterAsync(SaveCostCenter req, CostCenter? current, CancellationToken ct)
    {
        var f = new Dictionary<string, string>();
        var code = (req.Code ?? "").Trim().ToUpperInvariant(); var name = (req.Name ?? "").Trim();
        if (!Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9._-]{0,39}$")) f["code"] = "Use letters, digits, '.', '_' or '-' (up to 40 characters).";
        if (name.Length is < 2 or > 160) f["name"] = "Use 2–160 characters.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (await db.CostCenters.AnyAsync(x => x.Code == code && (current == null || x.Id != current.Id), ct))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["code"] = "Another cost center already uses this code." });
        return (code, name);
    }

    // ───────── helpers ─────────
    internal static void CheckVersion(int current, int? supplied)
    {
        if (supplied is null) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["version"] = "Reload and try again." });
        if (supplied != current) throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version.");
    }

    private static async Task SaveUniqueAsync(Func<Task> save, string conflictMessage)
    {
        try { await save(); }
        catch (DbUpdateException) { throw DomainException.Conflict(conflictMessage); } // lost a race with another save
    }

    /// <summary>True when walking up from <paramref name="start"/> reaches <paramref name="target"/> (start == target counts).</summary>
    private static bool Reaches(IReadOnlyDictionary<Guid, Guid?> parents, Guid start, Guid target)
    {
        var cur = (Guid?)start; var guard = 0;
        while (cur is { } id && guard++ < 1000) { if (id == target) return true; cur = parents.GetValueOrDefault(id); }
        return false;
    }

    /// <summary>Number of levels from <paramref name="id"/> up to the root, counting itself (a root has depth 1).</summary>
    private static int Depth(IReadOnlyDictionary<Guid, Guid?> parents, Guid id)
    {
        var d = 0; var cur = (Guid?)id;
        while (cur is { } c && d < 1000) { d++; cur = parents.GetValueOrDefault(c); }
        return d;
    }

    internal static List<CustomFieldDef> ParseFields(string json)
        => JsonSerializer.Deserialize<List<CustomFieldDef>>(json, Json) ?? [];

    private static CategoryDto ToDto(AssetCategory c, int assetCount)
        => new(c.Id, c.ParentId, c.Name, c.CodePrefix, c.DefaultUsefulLifeMonths, c.RequiresMaintenance, ParseFields(c.CustomFieldDefsJson), c.ArchivedAt != null, c.Version, assetCount);
}
