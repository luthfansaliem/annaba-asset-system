using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Vendors, makes/models, parts of assets and creating many assets at once (PRD MST-004/005, AST-005/007).</summary>
[Collection("db")]
public sealed class AssetCatalogTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "V" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
    private static string Uniq() => Guid.NewGuid().ToString("N")[..6];

    private async Task<TestBrowser> As(string role)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return b;
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<Guid> Cat(TestBrowser b) => await Created(await b.Post("/api/asset-categories", new { name = "Cat " + Uniq(), codePrefix = Prefix() }));
    private static async Task<JsonElement> Get(TestBrowser b, string url) => await (await b.Get(url)).Body();
    private static async Task<int> Ver(TestBrowser b, Guid id) => (await Get(b, $"/api/assets/{id}")).GetProperty("version").GetInt32();
    private static async Task<HttpResponseMessage> Put(TestBrowser b, Guid id, Guid cat, object? extra = null)
    {
        var cur = await Get(b, $"/api/assets/{id}");
        var body = new Dictionary<string, object?> { ["name"] = cur.GetProperty("name").GetString(), ["categoryId"] = cat, ["version"] = cur.GetProperty("version").GetInt32() };
        if (extra is not null) foreach (var p in extra.GetType().GetProperties()) body[p.Name] = p.GetValue(extra);
        return await b.SendAsync(HttpMethod.Put, $"/api/assets/{id}", body);
    }

    [Fact]
    public async Task Vendors_are_managed_like_other_master_data()
    {
        var mgr = await As("asset_manager"); var cust = await As("asset_custodian"); var plain = await As("user");
        var name = "Acme " + Uniq();
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/vendors", new { name = "x" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/vendors", new { name, email = "not-an-email" })).StatusCode);
        var id = await Created(await mgr.Post("/api/vendors", new { name, contactName = "Rina", email = "sales@acme.test", phone = "+62 811", taxId = "01.234", notes = "Preferred" }));
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/vendors", new { name = name.ToUpperInvariant() })).StatusCode);          // names are unique, ignoring case
        Assert.Equal(HttpStatusCode.OK, (await cust.Get("/api/vendors")).StatusCode); Assert.Equal(HttpStatusCode.Forbidden, (await cust.Post("/api/vendors", new { name = "Nope " + Uniq() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get("/api/vendors")).StatusCode);

        var v = (await Get(mgr, "/api/vendors")).EnumerateArray().First(x => x.GetProperty("id").GetGuid() == id).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await mgr.SendAsync(HttpMethod.Put, $"/api/vendors/{id}", new { name, contactName = "Rina Putri", version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.SendAsync(HttpMethod.Put, $"/api/vendors/{id}", new { name, version = v })).StatusCode);        // stale

        // in use: it can't be archived; free: it can, and comes back
        var cat = await Cat(mgr); var asset = await Created(await mgr.Post("/api/assets", new { name = "Bought from Acme", categoryId = cat, vendorId = id }));
        Assert.Equal(name, (await Get(mgr, $"/api/assets/{asset}")).GetProperty("vendorName").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/vendors/{id}/archive", new { })).StatusCode);
        var other = await Created(await mgr.Post("/api/vendors", new { name = "Spare " + Uniq() }));
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/vendors/{other}/archive", new { })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Bad vendor", categoryId = cat, vendorId = other })).StatusCode);   // archived vendors can't be chosen
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/vendors/{other}/restore", new { })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Ghost vendor", categoryId = cat, vendorId = Guid.NewGuid() })).StatusCode);
        foreach (var action in new[] { "vendor.create", "vendor.update", "vendor.archive", "vendor.restore" }) Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(a => a.Action == action).ToListAsync()));
    }

    [Fact]
    public async Task Models_belong_to_a_category_and_an_asset_may_only_use_one_of_its_own_category()
    {
        var mgr = await As("asset_manager"); var laptops = await Cat(mgr); var chairs = await Cat(mgr);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/asset-models", new { brand = "Dell", name = "5440" })).StatusCode);                    // no category
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/asset-models", new { categoryId = laptops, brand = "D", name = "5440" })).StatusCode);
        var brand = "Dell" + Uniq();
        var model = await Created(await mgr.Post("/api/asset-models", new { categoryId = laptops, brand, name = "Latitude 5440", notes = "14 inch" }));
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/asset-models", new { categoryId = laptops, brand = brand.ToLowerInvariant(), name = "LATITUDE 5440" })).StatusCode); // same make and model
        Assert.Contains((await Get(mgr, $"/api/asset-models?categoryId={laptops}")).EnumerateArray(), m => m.GetProperty("id").GetGuid() == model);
        Assert.DoesNotContain((await Get(mgr, $"/api/asset-models?categoryId={chairs}")).EnumerateArray(), m => m.GetProperty("id").GetGuid() == model);

        var ok = await Created(await mgr.Post("/api/assets", new { name = "Laptop", categoryId = laptops, modelId = model }));
        Assert.Equal($"{brand} Latitude 5440", (await Get(mgr, $"/api/assets/{ok}")).GetProperty("modelName").GetString());
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "Chair", categoryId = chairs, modelId = model })).StatusCode);       // model of another category

        var v = (await Get(mgr, $"/api/asset-models?categoryId={laptops}")).EnumerateArray().First(m => m.GetProperty("id").GetGuid() == model).GetProperty("version").GetInt32();
        Assert.Equal((HttpStatusCode)422, (await mgr.SendAsync(HttpMethod.Put, $"/api/asset-models/{model}", new { categoryId = chairs, brand, name = "Latitude 5440", version = v })).StatusCode); // in use: category is fixed
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/asset-models/{model}/archive", new { })).StatusCode);
    }

    [Fact]
    public async Task Parts_form_a_tree_that_cannot_loop_or_grow_too_deep_and_a_parent_cannot_be_archived_from_under_its_parts()
    {
        var mgr = await As("asset_manager"); var cat = await Cat(mgr);
        async Task<Guid> New(string n, Guid? parent = null) => await Created(await mgr.Post("/api/assets", new { name = n, categoryId = cat, parentAssetId = parent }));
        var server = await New("Server"); var disk = await New("Disk", server); var cache = await New("Cache module", disk);

        var detail = await Get(mgr, $"/api/assets/{disk}");
        Assert.Equal(server, detail.GetProperty("parentAssetId").GetGuid()); Assert.Equal("Server", detail.GetProperty("parentName").GetString()); Assert.Equal(1, detail.GetProperty("childCount").GetInt32());
        var kids = await Get(mgr, $"/api/assets?parentId={server}"); Assert.Equal(1, kids.GetProperty("total").GetInt32()); Assert.Equal(disk, kids.GetProperty("data")[0].GetProperty("id").GetGuid());
        Assert.Equal(1, (await Get(mgr, $"/api/assets?q=Server&pageSize=50")).GetProperty("data").EnumerateArray().First(a => a.GetProperty("id").GetGuid() == server).GetProperty("childCount").GetInt32());

        Assert.Equal((HttpStatusCode)422, (await Put(mgr, server, cat, new { parentAssetId = server })).StatusCode);                        // part of itself
        Assert.Equal((HttpStatusCode)422, (await Put(mgr, server, cat, new { parentAssetId = cache })).StatusCode);                         // would loop: server → cache → disk → server
        Assert.Equal((HttpStatusCode)422, (await Put(mgr, disk, cat, new { parentAssetId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{server}/archive", new { reason = "Retired rack" })).StatusCode);   // still has parts
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/assets/{disk}/archive", new { reason = "Retired disk" })).StatusCode);

        // depth: five levels are fine, a sixth is not
        var top = await New("L1"); var cur = top;
        for (var i = 2; i <= 5; i++) cur = await New($"L{i}", cur);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets", new { name = "L6", categoryId = cat, parentAssetId = cur })).StatusCode);
        // moving a whole branch that is already deep under a new parent is checked too
        var branchTop = await New("B1"); var b2 = await New("B2", branchTop); var b3 = await New("B3", b2);
        Assert.Equal((HttpStatusCode)422, (await Put(mgr, branchTop, cat, new { parentAssetId = cur })).StatusCode);

        // parts can be detached, then the parent can go
        Assert.Equal(HttpStatusCode.OK, (await Put(mgr, cache, cat, new { parentAssetId = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(mgr, disk, cat, new { parentAssetId = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/assets/{server}/archive", new { reason = "Retired rack" })).StatusCode);
        Assert.NotEqual(Guid.Empty, b3);
    }

    [Fact]
    public async Task Bulk_create_makes_numbered_assets_all_or_nothing()
    {
        var mgr = await As("asset_manager"); var cust = await As("asset_custodian"); var plain = await As("user"); var cat = await Cat(mgr);
        var template = new { name = "Chair Ergo", categoryId = cat, status = "InStock", acquisitionCost = 1_500_000m };
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets/bulk", new { template, count = 1 })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets/bulk", new { template, count = 101 })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets/bulk", new { template, count = 2, serialNos = new[] { "A", "B", "C" } })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets/bulk", new { template, count = 3, serialNos = new[] { "S-1", "s-1" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Post("/api/assets/bulk", new { template, count = 2 })).StatusCode);

        var res = await mgr.Post("/api/assets/bulk", new { template, count = 4, serialNos = new[] { "CH-1", "", "CH-3" } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var made = (await res.Body()).EnumerateArray().ToList();
        Assert.Equal(4, made.Count); Assert.Equal(4, made.Select(m => m.GetProperty("tag").GetString()).Distinct().Count());
        Assert.Equal(new[] { "CH-1", null, "CH-3", null }, made.Select(m => m.GetProperty("serialNo").ValueKind == JsonValueKind.Null ? null : m.GetProperty("serialNo").GetString()).ToArray());
        Assert.EndsWith("-000004", made[3].GetProperty("tag").GetString());
        Assert.Equal(4, (await Get(mgr, $"/api/assets?categoryId={cat}&pageSize=50")).GetProperty("total").GetInt32());
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(a => a.Action == "asset.bulk_create").ToListAsync()));
        Assert.Equal(HttpStatusCode.OK, (await cust.Post("/api/assets/bulk", new { template = new { name = "Stool", categoryId = cat }, count = 2 })).StatusCode); // custodians may create

        // a template that fails validation creates nothing at all, and an invalid custom reference rolls the whole batch back
        var before = (await Get(mgr, $"/api/assets?categoryId={cat}&pageSize=50")).GetProperty("total").GetInt32();
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/assets/bulk", new { template = new { name = "x", categoryId = cat }, count = 3 })).StatusCode);
        Assert.Equal(before, (await Get(mgr, $"/api/assets?categoryId={cat}&pageSize=50")).GetProperty("total").GetInt32());
        // a duplicate-looking serial against an existing asset is allowed (serials are descriptive, not keys), so only validation stops a batch
    }
}
