using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Application.Assets;

public sealed record VendorDto(Guid Id, string Name, string? ContactName, string? Email, string? Phone, string? TaxId, string? Notes, bool Archived, int Version, int AssetCount);
public sealed record SaveVendor(string? Name, string? ContactName, string? Email, string? Phone, string? TaxId, string? Notes, int? Version);
public sealed record ModelDto(Guid Id, Guid CategoryId, string CategoryName, string Brand, string Name, string? Notes, bool Archived, int Version, int AssetCount);
public sealed record SaveModel(Guid? CategoryId, string? Brand, string? Name, string? Notes, int? Version);

/// <summary>PRD MST-004/005: vendors and makes/models. Same rules as the other master data: per organisation, archived rather than deleted, audited, and checked for clashes.</summary>
public sealed class AssetCatalogService(IAppDb db, IClock clock, AuditWriter audit)
{
    private static readonly Regex Mail = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    // ───────── vendors ─────────
    public async Task<List<VendorDto>> VendorsAsync(bool includeArchived, CancellationToken ct = default)
    {
        var rows = await db.Vendors.AsNoTracking().Where(v => includeArchived || v.ArchivedAt == null).OrderBy(v => v.Name).ToListAsync(ct);
        var counts = await db.Assets.AsNoTracking().Where(a => a.VendorId != null).GroupBy(a => a.VendorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return rows.Select(v => new VendorDto(v.Id, v.Name, v.ContactName, v.Email, v.Phone, v.TaxId, v.Notes, v.ArchivedAt != null, v.Version, counts.GetValueOrDefault(v.Id))).ToList();
    }

    public async Task<VendorDto> CreateVendorAsync(SaveVendor req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var v = new Vendor { CreatedAt = clock.UtcNow };
        await ApplyVendorAsync(v, req, null, ct); db.Vendors.Add(v);
        audit.Record("vendor.create", "vendor", v.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = v.Name });
        await db.SaveChangesAsync(ct);
        return new VendorDto(v.Id, v.Name, v.ContactName, v.Email, v.Phone, v.TaxId, v.Notes, false, v.Version, 0);
    }

    public async Task<VendorDto> UpdateVendorAsync(Guid id, SaveVendor req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var v = await db.Vendors.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Vendor");
        if (v.ArchivedAt is not null) throw DomainException.Invariant("Archived vendors can't be edited. Restore it first.");
        AssetMasterService.CheckVersion(v.Version, req.Version);
        var before = v.Name; await ApplyVendorAsync(v, req, v, ct); v.Version++;
        audit.Record("vendor.update", "vendor", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, diff: before != v.Name ? [new AuditDiff("name", before, v.Name)] : null);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        return new VendorDto(v.Id, v.Name, v.ContactName, v.Email, v.Phone, v.TaxId, v.Notes, false, v.Version, await db.Assets.CountAsync(a => a.VendorId == id, ct));
    }

    public async Task SetVendorArchivedAsync(Guid id, bool archive, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var v = await db.Vendors.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Vendor");
        if (archive == (v.ArchivedAt is not null)) return;
        if (archive && await db.Assets.AnyAsync(a => a.VendorId == id && a.ArchivedAt == null, ct)) throw DomainException.Invariant("Active assets still use this vendor. Change them first.");
        v.ArchivedAt = archive ? clock.UtcNow : null; v.Version++;
        audit.Record(archive ? "vendor.archive" : "vendor.restore", "vendor", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyVendorAsync(Vendor v, SaveVendor req, Vendor? current, CancellationToken ct)
    {
        var f = new Dictionary<string, string>();
        var name = (req.Name ?? "").Trim(); string? T(string? s, int max, string field) { var x = string.IsNullOrWhiteSpace(s) ? null : s.Trim(); if (x is { } y && y.Length > max) f[field] = $"Use at most {max} characters."; return x; }
        var contact = T(req.ContactName, 120, "contactName"); var phone = T(req.Phone, 40, "phone"); var tax = T(req.TaxId, 40, "taxId"); var notes = T(req.Notes, 1000, "notes"); var email = T(req.Email, 254, "email");
        if (name.Length is < 2 or > 160) f["name"] = "Use 2–160 characters.";
        if (email is not null && !Mail.IsMatch(email)) f["email"] = "Enter a valid email address.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var lower = name.ToLowerInvariant();
        if (await db.Vendors.AnyAsync(x => x.ArchivedAt == null && x.Name.ToLower() == lower && (current == null || x.Id != current.Id), ct))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["name"] = "A vendor with this name already exists." });
        v.Name = name; v.ContactName = contact; v.Email = email; v.Phone = phone; v.TaxId = tax; v.Notes = notes;
    }

    // ───────── models ─────────
    public async Task<List<ModelDto>> ModelsAsync(Guid? categoryId, bool includeArchived, CancellationToken ct = default)
    {
        var q = db.AssetModels.AsNoTracking().Where(m => includeArchived || m.ArchivedAt == null);
        if (categoryId is { } c) q = q.Where(m => m.CategoryId == c);
        var rows = await q.OrderBy(m => m.Brand).ThenBy(m => m.Name).Select(m => new { m, Cat = db.AssetCategories.Where(x => x.Id == m.CategoryId).Select(x => x.Name).FirstOrDefault() }).ToListAsync(ct);
        var counts = await db.Assets.AsNoTracking().Where(a => a.ModelId != null).GroupBy(a => a.ModelId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return rows.Select(r => new ModelDto(r.m.Id, r.m.CategoryId, r.Cat ?? "", r.m.Brand, r.m.Name, r.m.Notes, r.m.ArchivedAt != null, r.m.Version, counts.GetValueOrDefault(r.m.Id))).ToList();
    }

    public async Task<ModelDto> CreateModelAsync(SaveModel req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var m = new AssetModel { CreatedAt = clock.UtcNow };
        await ApplyModelAsync(m, req, null, ct); db.AssetModels.Add(m);
        audit.Record("asset_model.create", "asset_model", m.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["brand"] = m.Brand, ["name"] = m.Name });
        await db.SaveChangesAsync(ct);
        return (await ModelsAsync(null, false, ct)).First(x => x.Id == m.Id);
    }

    public async Task<ModelDto> UpdateModelAsync(Guid id, SaveModel req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var m = await db.AssetModels.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Model");
        if (m.ArchivedAt is not null) throw DomainException.Invariant("Archived models can't be edited. Restore it first.");
        AssetMasterService.CheckVersion(m.Version, req.Version);
        if (req.CategoryId != m.CategoryId && await db.Assets.AnyAsync(a => a.ModelId == id, ct)) throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["categoryId"] = "The category can't change once assets use this model." });
        await ApplyModelAsync(m, req, m, ct); m.Version++;
        audit.Record("asset_model.update", "asset_model", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        return (await ModelsAsync(null, false, ct)).First(x => x.Id == id);
    }

    public async Task SetModelArchivedAsync(Guid id, bool archive, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var m = await db.AssetModels.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Model");
        if (archive == (m.ArchivedAt is not null)) return;
        if (archive && await db.Assets.AnyAsync(a => a.ModelId == id && a.ArchivedAt == null, ct)) throw DomainException.Invariant("Active assets still use this model. Change them first.");
        m.ArchivedAt = archive ? clock.UtcNow : null; m.Version++;
        audit.Record(archive ? "asset_model.archive" : "asset_model.restore", "asset_model", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyModelAsync(AssetModel m, SaveModel req, AssetModel? current, CancellationToken ct)
    {
        var f = new Dictionary<string, string>();
        var brand = (req.Brand ?? "").Trim(); var name = (req.Name ?? "").Trim(); var notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        if (brand.Length is < 2 or > 80) f["brand"] = "Use 2–80 characters.";
        if (name.Length is < 1 or > 120) f["name"] = "Use 1–120 characters.";
        if (notes is { Length: > 1000 }) f["notes"] = "Use at most 1000 characters.";
        var keepCat = current?.CategoryId;
        if (req.CategoryId is null || !await db.AssetCategories.AnyAsync(c => c.Id == req.CategoryId && (c.ArchivedAt == null || c.Id == keepCat), ct)) f["categoryId"] = "Choose an active category.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        var b = brand.ToLowerInvariant(); var n = name.ToLowerInvariant();
        if (await db.AssetModels.AnyAsync(x => x.ArchivedAt == null && x.CategoryId == req.CategoryId && x.Brand.ToLower() == b && x.Name.ToLower() == n && (current == null || x.Id != current.Id), ct))
            throw DomainException.Validation("Please correct the highlighted fields.", new Dictionary<string, string> { ["name"] = "This make and model already exists in the category." });
        m.CategoryId = req.CategoryId!.Value; m.Brand = brand; m.Name = name; m.Notes = notes;
    }
}
