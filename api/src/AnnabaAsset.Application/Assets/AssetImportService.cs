using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Application.Users;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

public sealed record ImportAssetsRequest(string? Csv, bool DryRun);
public sealed record AssetImportRow(int Line, string Name, string? Tag, string Status, string? Message);
public sealed record AssetImportResult(bool DryRun, int Total, int Created, int Failed, List<AssetImportRow> Rows);

/// <summary>
/// PRD AST-009. Bulk-register assets from a CSV (name + category required). Every row passes the same rules as a single create (custom fields, archived references,
/// per-category tag numbers, audit). A dry run validates and reports per row without writing; a real run keeps going past bad rows and reports them.
/// Columns (case/punctuation ignored): name, category (prefix or name), serial_no, status, location (code or name), cost_center (code), acquisition_date,
/// acquisition_cost, currency, warranty_until, notes; any other column named after one of the category's custom field keys fills that field.
/// </summary>
public sealed class AssetImportService(AssetService assets, IAppDb db, AuthorizationService authz, AuditWriter audit)
{
    public const int MaxRows = 500, MaxChars = 500_000;

    public async Task<AssetImportResult> ImportAsync(ImportAssetsRequest req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var perms = await authz.GetEffectivePermissionsAsync(actor.UserId, ct);
        if (!perms.Contains(Permissions.AssetsCreate)) throw DomainException.Denied(Permissions.AssetsCreate);
        var csv = req.Csv ?? "";
        if (csv.Length > MaxChars) throw DomainException.Validation("The file is too large.", new Dictionary<string, string> { ["csv"] = $"Use at most {MaxChars / 1000} KB." });
        var table = UserImportService.ParseCsv(csv);
        if (table.Count == 0) throw DomainException.Validation("The file is empty.", new Dictionary<string, string> { ["csv"] = "Add a header row and at least one asset." });
        var rawHeader = table[0].Select(h => h.Trim()).ToList();
        var header = rawHeader.Select(Norm).ToList();
        int Col(params string[] names) => header.FindIndex(h => names.Contains(h));
        int cName = Col("name", "assetname"), cCat = Col("category"), cSerial = Col("serialno", "serial", "serialnumber"), cStatus = Col("status"), cLoc = Col("location"),
            cCc = Col("costcenter"), cAcq = Col("acquisitiondate", "acquired"), cCost = Col("acquisitioncost", "cost"), cCur = Col("currency"), cWar = Col("warrantyuntil", "warranty"), cNotes = Col("notes");
        if (cName < 0 || cCat < 0) throw DomainException.Validation("Missing columns.", new Dictionary<string, string> { ["csv"] = "The first row must contain at least the columns name and category." });
        var data = table.Skip(1).Select((r, i) => (Line: i + 2, Row: r)).Where(x => x.Row.Any(c => c.Trim().Length > 0)).ToList();
        if (data.Count == 0) throw DomainException.Validation("No assets found.", new Dictionary<string, string> { ["csv"] = "Add at least one row under the header." });
        if (data.Count > MaxRows) throw DomainException.Validation("Too many rows.", new Dictionary<string, string> { ["csv"] = $"Import at most {MaxRows} assets at a time." });

        var cats = await db.AssetCategories.AsNoTracking().Where(c => c.ArchivedAt == null).ToListAsync(ct);
        var locs = await db.Locations.AsNoTracking().Where(l => l.ArchivedAt == null).ToListAsync(ct);
        var ccs = await db.CostCenters.AsNoTracking().Where(c => c.ArchivedAt == null).ToListAsync(ct);

        static string? Cell(List<string> r, int c) => c >= 0 && c < r.Count && r[c].Trim().Length > 0 ? r[c].Trim() : null;
        var rows = new List<AssetImportRow>(); var created = 0;
        foreach (var (line, r) in data)
        {
            var name = Cell(r, cName) ?? "";
            string Fail(string msg) { rows.Add(new(line, name, null, "error", msg)); return msg; }

            var catText = Cell(r, cCat);
            var cat = catText is null ? null : cats.FirstOrDefault(c => c.CodePrefix.Equals(catText, StringComparison.OrdinalIgnoreCase)) ?? cats.FirstOrDefault(c => c.Name.Equals(catText, StringComparison.OrdinalIgnoreCase));
            if (cat is null) { Fail($"Category '{catText}' was not found."); continue; }
            Guid? locId = null; Guid? ccId = null;
            if (Cell(r, cLoc) is { } lt)
            {
                var l = locs.FirstOrDefault(x => x.Code.Equals(lt, StringComparison.OrdinalIgnoreCase)) ?? locs.FirstOrDefault(x => x.Name.Equals(lt, StringComparison.OrdinalIgnoreCase));
                if (l is null) { Fail($"Location '{lt}' was not found."); continue; }
                locId = l.Id;
            }
            if (Cell(r, cCc) is { } ct2)
            {
                var c = ccs.FirstOrDefault(x => x.Code.Equals(ct2, StringComparison.OrdinalIgnoreCase));
                if (c is null) { Fail($"Cost center '{ct2}' was not found."); continue; }
                ccId = c.Id;
            }
            DateOnly? acq = null, war = null; decimal? cost = null;
            if (Cell(r, cAcq) is { } a) { if (!TryDate(a, out var d)) { Fail($"Acquisition date '{a}' must be YYYY-MM-DD."); continue; } acq = d; }
            if (Cell(r, cWar) is { } w) { if (!TryDate(w, out var d)) { Fail($"Warranty date '{w}' must be YYYY-MM-DD."); continue; } war = d; }
            if (Cell(r, cCost) is { } cs) { if (!decimal.TryParse(cs, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) || d < 0) { Fail($"Cost '{cs}' must be a positive number."); continue; } cost = d; }

            // columns named after the category's custom-field keys
            var custom = new Dictionary<string, System.Text.Json.JsonElement>();
            foreach (var def in AssetMasterService.ParseFields(cat.CustomFieldDefsJson))
            {
                var ci = header.FindIndex(h => h == Norm(def.Key) || h == Norm(def.Label));
                if (Cell(r, ci) is not { } v) continue;
                custom[def.Key] = def.Type switch
                {
                    "number" when decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => System.Text.Json.JsonSerializer.SerializeToElement(n),
                    "bool" when v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v.Equals("true", StringComparison.OrdinalIgnoreCase) => System.Text.Json.JsonSerializer.SerializeToElement(true),
                    "bool" when v.Equals("no", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase) => System.Text.Json.JsonSerializer.SerializeToElement(false),
                    _ => System.Text.Json.JsonSerializer.SerializeToElement(v),
                };
            }
            var status = Cell(r, cStatus) is { } st ? new string(st.Where(char.IsLetter).ToArray()) : null; // "In stock" → "Instock"; the enum parse is case-insensitive
            if (status is not null && status.Equals("Instock", StringComparison.OrdinalIgnoreCase)) status = "InStock";
            if (status is not null && status.Equals("Inuse", StringComparison.OrdinalIgnoreCase)) status = "InUse";
            var body = new SaveAsset(name, cat.Id, Cell(r, cSerial), status, locId, ccId, acq, cost, Cell(r, cCur), war, Cell(r, cNotes), custom, null);
            try
            {
                if (req.DryRun) { await assets.PreviewAsync(body, actor, ct); rows.Add(new(line, name, null, "ok", null)); }
                else { var made = await assets.CreateAsync(body, actor, client, ct); created++; rows.Add(new(line, name, made.Tag, "ok", null)); }
            }
            catch (DomainException e) when (e.Code != ErrorCodes.ReauthRequired)
            {
                rows.Add(new(line, name, null, "error", e.Fields is { Count: > 0 } ? string.Join(" ", e.Fields.Values) : e.Message));
            }
        }
        var failed = rows.Count(x => x.Status == "error");
        if (!req.DryRun)
        {
            audit.Record("asset.import", "asset", null, Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["total"] = rows.Count.ToString(), ["created"] = created.ToString(), ["failed"] = failed.ToString() });
            await db.SaveChangesAsync(ct);
        }
        return new AssetImportResult(req.DryRun, rows.Count, created, failed, rows);
    }

    private static string Norm(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    private static bool TryDate(string s, out DateOnly d) => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    // ───────── export ─────────
    /// <summary>CSV of the register (optionally filtered). The cost column is only present for people who may see costs; cells that could be read as formulas are neutralised.</summary>
    public async Task<string> ExportAsync(AssetQuery q, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var canCost = (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).Contains(Permissions.AssetsViewCost);
        var page = await assets.ListAsync(q with { Page = 1, PageSize = AssetService.PageSizeMax }, ct); // validates the filter the same way the list does
        var ids = new List<Guid>(); var total = page.Total;
        var all = new List<AssetListItem>();
        for (var p = 1; all.Count < total && p <= 2000; p++)
        {
            var chunk = p == 1 ? page : await assets.ListAsync(q with { Page = p, PageSize = AssetService.PageSizeMax }, ct);
            if (chunk.Data.Count == 0) break;
            all.AddRange(chunk.Data); ids.AddRange(chunk.Data.Select(a => a.Id));
        }
        if (all.Count < total) throw DomainException.Invariant($"The register has {total:N0} matching assets, more than can be exported at once. Filter by category, location or status and export in parts."); // never hand over a file that only looks complete
        var extra = await db.Assets.AsNoTracking().Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.AcquisitionDate, a.AcquisitionCost, a.Currency, a.Notes, LocCode = a.Location != null ? a.Location.Code : null, CcCode = a.CostCenter != null ? a.CostCenter.Code : null }).ToDictionaryAsync(x => x.Id, ct);

        var sb = new StringBuilder();
        var cols = new List<string> { "tag", "name", "category", "serial_no", "status", "location", "cost_center", "acquisition_date" };
        if (canCost) cols.Add("acquisition_cost");
        cols.AddRange(["currency", "warranty_until", "notes", "archived"]);
        sb.Append(string.Join(',', cols)).Append("\r\n");
        foreach (var a in all)
        {
            var e = extra[a.Id];
            var cells = new List<string?> { a.Tag, a.Name, a.CategoryName, a.SerialNo, a.Status, e.LocCode, e.CcCode, e.AcquisitionDate?.ToString("yyyy-MM-dd") };
            if (canCost) cells.Add(e.AcquisitionCost?.ToString(CultureInfo.InvariantCulture));
            cells.AddRange([e.Currency, a.WarrantyUntil?.ToString("yyyy-MM-dd"), e.Notes, a.Archived ? "yes" : "no"]);
            sb.Append(string.Join(',', cells.Select(Csv))).Append("\r\n");
        }
        audit.Record("asset.export", "asset", null, Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["rows"] = all.Count.ToString() });
        await db.SaveChangesAsync(ct);
        return sb.ToString();
    }

    /// <summary>Quotes a cell, and prefixes ' when a spreadsheet would run it as a formula (=, +, -, @, tab, CR). Numbers written by us are safe and skip the prefix.</summary>
    internal static string Csv(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (v[0] is '=' or '+' or '@' or '\t' or '\r' || (v[0] == '-' && !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out _))) v = "'" + v;
        return v.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}
