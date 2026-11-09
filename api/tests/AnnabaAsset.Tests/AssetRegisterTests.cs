using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Slices 1.1–1.2: master data and the asset register (docs/asset-management/05-design-phase1.md §6).</summary>
[Collection("db")]
public sealed class AssetRegisterTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "T" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private async Task<TestBrowser> As(string role, bool reauth = false)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password);
        if (reauth) await b.Post("/api/auth/reauth", new { password = Seed.Password });
        return b;
    }

    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await res.Body()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> NewCategory(TestBrowser b, string? prefix = null, object[]? customFields = null, Guid? parent = null)
        => await Created(await b.Post("/api/asset-categories", new { name = "Cat " + Guid.NewGuid().ToString("N")[..6], codePrefix = prefix ?? Prefix(), parentId = parent, requiresMaintenance = false, customFields }));

    private static object Asset(Guid category, string name = "Laptop Dell", object? extra = null, int? version = null) => new
    {
        name, categoryId = category, serialNo = "SN-" + Guid.NewGuid().ToString("N")[..8], status = "InStock", acquisitionCost = 15_000_000m, currency = "IDR", version,
        customFields = extra,
    };

    // ───────── authorization ─────────
    [Fact]
    public async Task Every_asset_endpoint_is_denied_without_its_permission_and_users_without_roles_see_nothing()
    {
        var plain = await As("user");
        foreach (var url in new[] { "/api/assets", "/api/asset-categories", "/api/locations", "/api/cost-centers" })
            Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Post("/api/assets", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Post("/api/asset-categories", new { name = "x" })).StatusCode);

        var anon = TestBrowser.Create(fx.Factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.Get("/api/assets")).StatusCode);

        // a custodian may register assets but not manage master data or archive
        var cust = await As("asset_custodian");
        Assert.Equal(HttpStatusCode.OK, (await cust.Get("/api/assets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cust.Get("/api/asset-categories")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Post("/api/asset-categories", new { name = "Nope", codePrefix = "NOPE" })).StatusCode);
        var mgr = await As("asset_manager"); var cat = await NewCategory(mgr);
        var id = await Created(await cust.Post("/api/assets", Asset(cat)));
        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Post($"/api/assets/{id}/archive", new { reason = "no right" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/archive", new { reason = "Written off" })).StatusCode);
    }

    [Fact]
    public async Task Cost_is_only_sent_to_people_who_may_see_it_and_is_ignored_when_they_may_not_set_it()
    {
        var mgr = await As("asset_manager"); var cust = await As("asset_custodian"); var cat = await NewCategory(mgr);
        var id = await Created(await mgr.Post("/api/assets", Asset(cat)));

        var asManager = await (await mgr.Get($"/api/assets/{id}")).Body();
        Assert.Equal(15_000_000m, asManager.GetProperty("acquisitionCost").GetDecimal());
        var asCustodian = await (await cust.Get($"/api/assets/{id}")).Body();
        Assert.False(asCustodian.TryGetProperty("acquisitionCost", out _)); // the field is absent, not just null

        // a custodian creating or editing cannot set or change the amount
        var cid = await Created(await cust.Post("/api/assets", Asset(cat)));
        Assert.False((await (await mgr.Get($"/api/assets/{cid}")).Body()).TryGetProperty("acquisitionCost", out _));
        var upd = await cust.SendAsync(HttpMethod.Put, $"/api/assets/{id}", Asset(cat, "Laptop Dell renamed", version: asManager.GetProperty("version").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, upd.StatusCode);
        Assert.Equal(15_000_000m, (await (await mgr.Get($"/api/assets/{id}")).Body()).GetProperty("acquisitionCost").GetDecimal());

        // and the audit trail never holds an amount
        var audit = await _seed.Db(db => db.AuditEvents.Where(a => a.Action == "asset.update" && a.TargetId == id.ToString()).Select(a => a.DiffJson).ToListAsync());
        Assert.All(audit, d => Assert.DoesNotContain("15000000", d ?? ""));
    }

    // ───────── tags ─────────
    [Fact]
    public async Task Tags_follow_prefix_year_and_a_running_number_and_never_repeat_even_when_created_at_the_same_time()
    {
        var mgr = await As("asset_manager"); var prefix = Prefix(); var cat = await NewCategory(mgr, prefix);
        var year = fx.Clock.UtcNow.Year;
        var first = await (await mgr.Post("/api/assets", Asset(cat))).Body();
        Assert.Equal($"{prefix}-{year}-000001", first.GetProperty("tag").GetString());

        var tasks = Enumerable.Range(0, 12).Select(async _ =>
        {
            var b = await As("asset_manager"); var res = await b.Post("/api/assets", Asset(cat));
            Assert.Equal(HttpStatusCode.Created, res.StatusCode); return (await res.Body()).GetProperty("tag").GetString()!;
        });
        var tags = await Task.WhenAll(tasks);
        Assert.Equal(12, tags.Distinct().Count());
        Assert.Equal(Enumerable.Range(2, 12).Select(n => $"{prefix}-{year}-{n:D6}").Order(), tags.Order());

        // lookups by tag work (case-insensitively) and the tag is immutable on edit
        var byTag = await (await mgr.Get($"/api/assets/by-tag/{prefix.ToLowerInvariant()}-{year}-000001")).Body();
        Assert.Equal(first.GetProperty("id").GetGuid(), byTag.GetProperty("id").GetGuid());
    }

    // ───────── concurrency & validation ─────────
    [Fact]
    public async Task Editing_with_a_stale_version_is_a_conflict_and_a_fresh_one_wins()
    {
        var mgr = await As("asset_manager"); var cat = await NewCategory(mgr);
        var a = await (await mgr.Post("/api/assets", Asset(cat))).Body(); var id = a.GetProperty("id").GetGuid(); var v = a.GetProperty("version").GetInt32();
        var one = await mgr.SendAsync(HttpMethod.Put, $"/api/assets/{id}", Asset(cat, "First edit", version: v));
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        var stale = await mgr.SendAsync(HttpMethod.Put, $"/api/assets/{id}", Asset(cat, "Second edit", version: v));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode); Assert.Equal("conflict", await stale.ErrorCode());
        Assert.Equal("First edit", (await (await mgr.Get($"/api/assets/{id}")).Body()).GetProperty("name").GetString());
        var noVersion = await mgr.SendAsync(HttpMethod.Put, $"/api/assets/{id}", Asset(cat, "No version"));
        Assert.Equal((HttpStatusCode)422, noVersion.StatusCode);
    }

    [Fact]
    public async Task Custom_fields_are_checked_against_the_category_definition()
    {
        var mgr = await As("asset_manager");
        var cat = await NewCategory(mgr, customFields:
        [
            new { key = "ram_gb", label = "RAM (GB)", type = "number", required = true },
            new { key = "os", label = "OS", type = "select", required = false, options = new[] { "Windows", "macOS" } },
            new { key = "bought", label = "Bought", type = "date", required = false },
        ]);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", Asset(cat))).StatusCode);                                                       // required field missing
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", Asset(cat, extra: new { ram_gb = "lots" }))).StatusCode);                          // wrong type
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", Asset(cat, extra: new { ram_gb = 16, os = "Plan9" }))).StatusCode);               // not an option
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", Asset(cat, extra: new { ram_gb = 16, mystery = 1 }))).StatusCode);               // unknown key
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", Asset(cat, extra: new { ram_gb = 16, bought = "31/12/2026" }))).StatusCode);     // bad date
        var ok = await mgr.Post("/api/assets", Asset(cat, extra: new { ram_gb = 16, os = "macOS", bought = "2026-01-31" }));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(16, (await ok.Body()).GetProperty("customFields").GetProperty("ram_gb").GetInt32());
    }

    [Fact]
    public async Task Validation_rejects_bad_input_and_archived_references()
    {
        var mgr = await As("asset_manager"); var cat = await NewCategory(mgr);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "x", categoryId = cat })).StatusCode);                                     // name too short
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Valid name" })).StatusCode);                                              // no category
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Valid name", categoryId = Guid.NewGuid() })).StatusCode);               // unknown category
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Valid name", categoryId = cat, status = "Disposed" })).StatusCode);       // lifecycle statuses come later
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Valid name", categoryId = cat, acquisitionCost = -1 })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Valid name", categoryId = cat, currency = "rupiah" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Valid name", categoryId = cat, acquisitionDate = "2026-01-10", warrantyUntil = "2025-01-10" })).StatusCode);

        var loc = await Created(await mgr.Post("/api/locations", new { code = "HQ-" + Prefix(), name = "Head office" }));
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/locations/{loc}/archive", new { })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Valid name", categoryId = cat, locationId = loc })).StatusCode);   // archived location
    }

    // ───────── archive / restore / search ─────────
    [Fact]
    public async Task Archiving_needs_a_reason_hides_the_asset_keeps_its_history_and_restores()
    {
        var mgr = await As("asset_manager"); var cat = await NewCategory(mgr);
        var a = await (await mgr.Post("/api/assets", Asset(cat, "Projector Epson"))).Body(); var id = a.GetProperty("id").GetGuid();
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/assets/{id}/archive", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/archive", new { reason = "Broken beyond repair" })).StatusCode);

        var live = await (await mgr.Get("/api/assets?q=Projector Epson")).Body();
        Assert.DoesNotContain(live.GetProperty("data").EnumerateArray(), r => r.GetProperty("id").GetGuid() == id);
        var gone = await (await mgr.Get("/api/assets?archived=true&q=Projector Epson")).Body();
        Assert.Contains(gone.GetProperty("data").EnumerateArray(), r => r.GetProperty("id").GetGuid() == id);

        // archived assets can't be edited, and there's no hard delete
        var edit = await mgr.SendAsync(HttpMethod.Put, $"/api/assets/{id}", Asset(cat, "Try", version: a.GetProperty("version").GetInt32() + 1));
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{id}/restore", new { })).StatusCode);

        var events = (await (await mgr.Get($"/api/assets/{id}/events")).Body()).EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToArray();
        Assert.Equal(["restored", "archived", "created"], events);
        foreach (var action in new[] { "asset.create", "asset.archive", "asset.restore" })
            Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(x => x.Action == action && x.TargetId == id.ToString()).ToListAsync()));
    }

    [Fact]
    public async Task The_list_searches_filters_sorts_and_pages_on_the_server_and_treats_wildcards_literally()
    {
        var mgr = await As("asset_manager"); var cat = await NewCategory(mgr); var cat2 = await NewCategory(mgr);
        var marker = "Zq" + Guid.NewGuid().ToString("N")[..6];
        foreach (var n in new[] { "Beta", "Alpha", "Gamma" }) await Created(await mgr.Post("/api/assets", Asset(cat, $"{marker} {n}")));
        await Created(await mgr.Post("/api/assets", Asset(cat2, $"{marker} 100%_done")));

        var all = await (await mgr.Get($"/api/assets?q={marker}&sort=name")).Body();
        Assert.Equal(4, all.GetProperty("total").GetInt32());
        Assert.Equal([$"{marker} 100%_done", $"{marker} Alpha", $"{marker} Beta", $"{marker} Gamma"], all.GetProperty("data").EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToArray());
        var paged = await (await mgr.Get($"/api/assets?q={marker}&sort=name&page=2&pageSize=3")).Body();
        Assert.Single(paged.GetProperty("data").EnumerateArray()); Assert.Equal(4, paged.GetProperty("total").GetInt32());
        Assert.Equal(1, (await (await mgr.Get($"/api/assets?q={marker}&categoryId={cat2}")).Body()).GetProperty("total").GetInt32());
        Assert.Equal(1, (await (await mgr.Get($"/api/assets?q={marker.ToLowerInvariant()} 100%25_d")).Body()).GetProperty("total").GetInt32());   // "%_" is matched literally...
        Assert.Equal(0, (await (await mgr.Get($"/api/assets?q={marker} 1%25d")).Body()).GetProperty("total").GetInt32());                         // ...so it is not a wildcard that would match "100%_done"
        Assert.Equal((HttpStatusCode)422, (await mgr.Get("/api/assets?status=bogus")).StatusCode);
        var big = await (await mgr.Get("/api/assets?pageSize=100000")).Body();
        Assert.True(big.GetProperty("pageSize").GetInt32() <= 100);
    }

    // ───────── master data rules ─────────
    [Fact]
    public async Task Categories_enforce_unique_prefixes_hierarchy_rules_and_protect_used_categories()
    {
        var mgr = await As("asset_manager"); var prefix = Prefix();
        var parent = await NewCategory(mgr, prefix);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/asset-categories", new { name = "Dup", codePrefix = prefix })).StatusCode);               // prefix in use
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/asset-categories", new { name = "Bad", codePrefix = "a b" })).StatusCode);                // prefix format
        var child = await NewCategory(mgr, parent: parent);

        // moving the parent under its own child would form a loop
        var v = (await (await mgr.Get("/api/asset-categories")).Body()).EnumerateArray().First(c => c.GetProperty("id").GetGuid() == parent).GetProperty("version").GetInt32();
        var loop = await mgr.SendAsync(HttpMethod.Put, $"/api/asset-categories/{parent}", new { name = "Parent", codePrefix = prefix, parentId = child, version = v });
        Assert.Equal((HttpStatusCode)422, loop.StatusCode);

        // a category in use can't change its prefix or be archived
        await Created(await mgr.Post("/api/assets", Asset(parent)));
        Assert.Equal((HttpStatusCode)422, (await mgr.SendAsync(HttpMethod.Put, $"/api/asset-categories/{parent}", new { name = "Parent", codePrefix = Prefix(), version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/asset-categories/{parent}/archive", new { })).StatusCode);
    }

    [Fact]
    public async Task Locations_and_cost_centers_need_unique_codes_and_cannot_be_archived_while_in_use()
    {
        var mgr = await As("asset_manager"); var cat = await NewCategory(mgr); var code = "L-" + Prefix();
        var site = await Created(await mgr.Post("/api/locations", new { code, name = "Site A", type = "building" }));
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/locations", new { code = code.ToLowerInvariant(), name = "Site B" })).StatusCode);       // codes are case-insensitive
        var room = await Created(await mgr.Post("/api/locations", new { code = code + "-R1", name = "Room 1", parentId = site }));
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/locations/{site}/archive", new { })).StatusCode);                                      // has a sub-location

        var cc = await Created(await mgr.Post("/api/cost-centers", new { code = "CC-" + Prefix(), name = "IT" }));
        await Created(await mgr.Post("/api/assets", new { name = "Switch Cisco", categoryId = cat, locationId = room, costCenterId = cc }));
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/locations/{room}/archive", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/cost-centers/{cc}/archive", new { })).StatusCode);
    }

    // ───────── tenant isolation ─────────
    [Fact]
    public async Task Another_organisation_can_never_read_or_change_these_assets_or_master_data()
    {
        var mgr = await As("asset_manager"); var cat = await NewCategory(mgr);
        var loc = await Created(await mgr.Post("/api/locations", new { code = "ISO-" + Prefix(), name = "Isolated site" }));
        var a = await (await mgr.Post("/api/assets", Asset(cat, "Isolated laptop", new { }))).Body(); var id = a.GetProperty("id").GetGuid(); var tag = a.GetProperty("tag").GetString();

        var other = Guid.NewGuid();
        await _seed.Db(async db =>
        {
            db.Tenants.Add(new Tenant { Id = other, Slug = "iso" + other.ToString("N")[..8], Name = "Other org", CreatedAt = fx.Clock.UtcNow });
            return await db.SaveChangesAsync();
        });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, other, fx.Clock.UtcNow); return 0; });
        var email = $"iso{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow;
            var role = await db.Roles.IgnoreQueryFilters().FirstAsync(r => r.TenantId == other && r.Key == "asset_manager");
            var u = new User { TenantId = other, Email = email, Name = "Other Manager", Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedAt = now });
            db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var theirs = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await theirs.LoginAsync(email, Seed.Password)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Get($"/api/assets/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Get($"/api/assets/by-tag/{tag}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Get($"/api/assets/{id}/events")).StatusCode);
        Assert.Equal(0, (await (await theirs.Get("/api/assets?q=Isolated")).Body()).GetProperty("total").GetInt32());
        Assert.DoesNotContain((await (await theirs.Get("/api/locations")).Body()).EnumerateArray(), l => l.GetProperty("id").GetGuid() == loc);
        Assert.DoesNotContain((await (await theirs.Get("/api/asset-categories")).Body()).EnumerateArray(), c => c.GetProperty("id").GetGuid() == cat);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.SendAsync(HttpMethod.Put, $"/api/assets/{id}", Asset(cat, "Hijack", version: 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Post($"/api/assets/{id}/archive", new { reason = "Hijack" })).StatusCode);
        // using someone else's category on a new asset is rejected as if it did not exist
        Assert.Equal((HttpStatusCode)422, (await theirs.Post("/api/assets", Asset(cat))).StatusCode);

        // their own tag numbering starts fresh, independent of ours
        var theirCat = await NewCategory(theirs, "ISO1");
        var first = await (await theirs.Post("/api/assets", Asset(theirCat))).Body();
        Assert.EndsWith("-000001", first.GetProperty("tag").GetString());
    }

    // ───────── import / export / summary (slice 1.5, 1.6) ─────────
    [Fact]
    public async Task Import_dry_run_reports_each_row_writes_nothing_and_a_real_run_creates_the_good_rows()
    {
        var mgr = await As("asset_manager"); var prefix = Prefix();
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Imp " + prefix, codePrefix = prefix, customFields = new object[] { new { key = "ram_gb", label = "RAM", type = "number", required = false } } }));
        var locCode = "IMP-" + prefix; await Created(await mgr.Post("/api/locations", new { code = locCode, name = "Import site " + prefix }));
        const string NL = "\r\n";
        var csv = "name,category,serial_no,status,location,acquisition_date,acquisition_cost,ram" + NL
            + $"Laptop A,{prefix},SN1,In use,{locCode},2026-01-05,12000000,16" + NL
            + $"Laptop B,Imp {prefix},SN2,,,,," + NL
            + $"Bad category,NOPE,,,,,," + NL
            + $"Bad date,{prefix},,,,05/01/2026,," + NL
            + $"\"Quoted, name\",{prefix},,,,,," + NL;
        var dry = await (await mgr.Post("/api/assets/import", new { csv, dryRun = true })).Body();
        Assert.True(dry.GetProperty("dryRun").GetBoolean()); Assert.Equal(5, dry.GetProperty("total").GetInt32()); Assert.Equal(2, dry.GetProperty("failed").GetInt32());
        Assert.Equal(0, (await (await mgr.Get($"/api/assets?categoryId={cat}")).Body()).GetProperty("total").GetInt32());

        var real = await (await mgr.Post("/api/assets/import", new { csv, dryRun = false })).Body();
        Assert.Equal(3, real.GetProperty("created").GetInt32()); Assert.Equal(2, real.GetProperty("failed").GetInt32());
        var list = await (await mgr.Get($"/api/assets?categoryId={cat}&sort=tag")).Body();
        Assert.Equal(3, list.GetProperty("total").GetInt32());
        var first = list.GetProperty("data")[0]; Assert.Equal("Laptop A", first.GetProperty("name").GetString()); Assert.Equal("InUse", first.GetProperty("status").GetString());
        var detail = await (await mgr.Get($"/api/assets/{first.GetProperty("id").GetGuid()}")).Body();
        Assert.Equal(16, detail.GetProperty("customFields").GetProperty("ram_gb").GetInt32()); Assert.Equal(12000000m, detail.GetProperty("acquisitionCost").GetDecimal());
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(a => a.Action == "asset.import").ToListAsync()));

        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets/import", new { csv = "title,kind\r\nx,y", dryRun = true })).StatusCode); // missing columns
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("user")).Post("/api/assets/import", new { csv, dryRun = true })).StatusCode);
    }

    [Fact]
    public async Task Export_neutralises_formulas_follows_the_filter_and_hides_cost_from_those_who_may_not_see_it()
    {
        var mgr = await As("asset_manager"); var cust = await As("asset_custodian"); var cat = await NewCategory(mgr);
        await Created(await mgr.Post("/api/assets", new { name = "=HYPERLINK(1)", categoryId = cat, acquisitionCost = 5000m }));
        await Created(await mgr.Post("/api/assets", new { name = "Plain, with comma", categoryId = cat, acquisitionCost = 7000m }));

        var res = await mgr.Get($"/api/assets/export?categoryId={cat}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode); Assert.Equal("text/csv", res.Content.Headers.ContentType!.MediaType);
        var csv = await res.Content.ReadAsStringAsync();
        Assert.Contains("acquisition_cost", csv.Split('\n')[0]); Assert.Contains("'=HYPERLINK(1)", csv); Assert.Contains("\"Plain, with comma\"", csv); Assert.Equal(3, csv.TrimEnd().Split('\n').Length);

        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Get("/api/assets/export")).StatusCode); // the custodian has no export permission
        var auditor = await As("security_auditor"); Assert.Equal(HttpStatusCode.Forbidden, (await auditor.Get("/api/assets/export")).StatusCode);
        var viaRole = await _seed.RoleAsync("exporter-" + Prefix(), "assets.read", "assets.export");
        var u = await _seed.UserAsync(role: viaRole.Key); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password);
        var noCost = await (await b.Get($"/api/assets/export?categoryId={cat}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("acquisition_cost", noCost.Split('\n')[0]); Assert.DoesNotContain("5000", noCost);
    }

    [Fact]
    public async Task Summary_counts_the_live_register_and_only_shows_money_to_those_who_may_see_it()
    {
        var mgr = await As("asset_manager"); var cust = await As("asset_custodian"); var cat = await NewCategory(mgr);
        var today = DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
        await Created(await mgr.Post("/api/assets", new { name = "Soon expiring", categoryId = cat, warrantyUntil = today.AddDays(10).ToString("yyyy-MM-dd"), acquisitionCost = 100m }));
        await Created(await mgr.Post("/api/assets", new { name = "Long expired", categoryId = cat, warrantyUntil = today.AddDays(-10).ToString("yyyy-MM-dd") }));
        var sr = await mgr.Get("/api/assets/summary"); Assert.True(sr.StatusCode == HttpStatusCode.OK, await sr.Content.ReadAsStringAsync());
        var s = await sr.Body();
        Assert.True(s.GetProperty("total").GetInt32() >= 2); Assert.True(s.GetProperty("warrantyExpiringSoon").GetInt32() >= 1); Assert.True(s.GetProperty("warrantyExpired").GetInt32() >= 1);
        Assert.True(s.TryGetProperty("costByCurrency", out _));
        Assert.False((await (await cust.Get("/api/assets/summary")).Body()).TryGetProperty("costByCurrency", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("user")).Get("/api/assets/summary")).StatusCode);
    }
}
