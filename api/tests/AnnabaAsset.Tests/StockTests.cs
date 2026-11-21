using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>
/// Consumables in stock (docs/asset-management/09-feature-notes.md, "Stok ATK &amp; APD"): items, receipts with a moving average cost, issues to a person or cost center,
/// transfers, corrections after a count, never below zero, the low-stock note, costs hidden without assets.view_cost, and the ledger that can't be edited.
/// Each test runs in its own organisation.
/// </summary>
[Collection("db")]
public sealed class StockTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string P() => Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(Guid Tenant, TestBrowser Mgr, Guid Site, Guid Mess, Guid Cc);

    private async Task<(TestBrowser b, User u)> LoginIn(Guid tenant, string role)
    {
        var email = $"st{Guid.NewGuid():N}@test.local"; User? made = null;
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Stock " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); made = u; return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return (b, made!);
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "st" + tenant.ToString("N")[..8], Name = "Stock org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var (mgr, _) = await LoginIn(tenant, "asset_manager");
        var site = await Id(await mgr.Post("/api/locations", new { code = "GDG-" + P(), name = "Gudang site" }));
        var mess = await Id(await mgr.Post("/api/locations", new { code = "MES-" + P(), name = "Mess karyawan" }));
        var cc = await Id(await mgr.Post("/api/cost-centers", new { code = "CC-" + P(), name = "Produksi" }));
        return new World(tenant, mgr, site, mess, cc);
    }
    private static async Task<Guid> Id(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<JsonElement> Ok(HttpResponseMessage res) { Assert.True(res.StatusCode == HttpStatusCode.OK, await res.Content.ReadAsStringAsync()); return await res.Body(); }
    private static async Task<string?> Field(HttpResponseMessage res, string name)
    {
        Assert.Equal((HttpStatusCode)422, res.StatusCode);
        var b = await res.Body(); return b.GetProperty("error").TryGetProperty("fields", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.GetString() : null;
    }
    private static async Task<Guid> NewItem(TestBrowser b, string code, string name, string group, string unit, decimal min)
    {
        var r = await b.Post("/api/stock/items", new { code, name, group, unit, minQty = min });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync()); return (await r.Body()).GetProperty("item").GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Receipts_issues_transfers_and_counts_keep_the_ledger_and_balances_in_step()
    {
        var w = await NewWorld();
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/items", new { code = "x", name = "Helm", group = "APD", unit = "pcs" }), "code"));
        var helm = await NewItem(w.Mgr, "apd-helm-" + P(), "Helm safety putih", "APD", "pcs", 10);
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/items", new { code = (await Ok(await w.Mgr.Get($"/api/stock/items/{helm}"))).GetProperty("item").GetProperty("code").GetString(), name = "Dup", group = "APD", unit = "pcs" }), "code"));

        // receive 20 at 50,000 then 20 at 70,000: the average becomes 60,000
        var r1 = await Ok(await w.Mgr.Post("/api/stock/receive", new { itemId = helm, locationId = w.Site, qty = 20, unitCost = 50000, reference = "SJ-001" }));
        Assert.Equal(20m, r1.GetProperty("item").GetProperty("onHand").GetDecimal());
        var r2 = await Ok(await w.Mgr.Post("/api/stock/receive", new { itemId = helm, locationId = w.Site, qty = 20, unitCost = 70000 }));
        Assert.Equal(60000m, r2.GetProperty("item").GetProperty("avgCost").GetDecimal());
        Assert.Equal(2_400_000m, r2.GetProperty("item").GetProperty("value").GetDecimal());

        // issue APD to a worker and ATK to a cost center; not more than there is, and it must go to someone
        var (worker, wu) = await LoginIn(w.Tenant, "user");
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/issue", new { itemId = helm, locationId = w.Site, qty = 1 }), "toUserId"));
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/issue", new { itemId = helm, locationId = w.Site, qty = 41, toUserId = wu.Id }), "qty"));
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/issue", new { itemId = helm, locationId = w.Site, qty = 1.555, toUserId = wu.Id }), "qty"));
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/issue", new { itemId = helm, locationId = w.Mess, qty = 1, toUserId = wu.Id }), "qty")); // nothing at the mess yet
        await Ok(await w.Mgr.Post("/api/stock/issue", new { itemId = helm, locationId = w.Site, qty = 2, toUserId = wu.Id, note = "Pekerja baru" }));
        await Ok(await w.Mgr.Post("/api/stock/issue", new { itemId = helm, locationId = w.Site, qty = 3, costCenterId = w.Cc }));

        // move 10 to the mess, then a count there finds 9
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/transfer", new { itemId = helm, fromLocationId = w.Site, toLocationId = w.Site, qty = 1 }), "toLocationId"));
        await Ok(await w.Mgr.Post("/api/stock/transfer", new { itemId = helm, fromLocationId = w.Site, toLocationId = w.Mess, qty = 10 }));
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/adjust", new { itemId = helm, locationId = w.Mess, countedQty = 9 }), "reason"));
        Assert.NotNull(await Field(await w.Mgr.Post("/api/stock/adjust", new { itemId = helm, locationId = w.Mess, countedQty = 10, reason = "Hitung ulang" }), "countedQty")); // no change
        var d = await Ok(await w.Mgr.Post("/api/stock/adjust", new { itemId = helm, locationId = w.Mess, countedQty = 9, reason = "Stock opname mess, 1 rusak" }));

        Assert.Equal(34m, d.GetProperty("item").GetProperty("onHand").GetDecimal());
        var bal = d.GetProperty("balances").EnumerateArray().ToDictionary(b => b.GetProperty("locationId").GetGuid(), b => b.GetProperty("qty").GetDecimal());
        Assert.Equal(25m, bal[w.Site]); Assert.Equal(9m, bal[w.Mess]);
        var kinds = d.GetProperty("movements").EnumerateArray().Select(m => m.GetProperty("kind").GetString()).ToList();
        Assert.Equal(["Adjustment", "TransferIn", "TransferOut", "Issue", "Issue", "Receipt", "Receipt"], kinds);
        Assert.Equal(-1m, d.GetProperty("movements")[0].GetProperty("qty").GetDecimal());

        // the worker sees what they were given, without cost
        var mine = await Ok(await worker.Get("/api/me/stock-issues"));
        var given = Assert.Single(mine.EnumerateArray());
        Assert.Equal(2m, given.GetProperty("qty").GetDecimal()); Assert.False(given.TryGetProperty("cost", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await worker.Post("/api/stock/issue", new { itemId = helm, locationId = w.Site, qty = 1, toUserId = wu.Id })).StatusCode);

        // a custodian hands out stock but sees no money and can't correct counts
        var (cust, _) = await LoginIn(w.Tenant, "asset_custodian");
        var asCust = await Ok(await cust.Get($"/api/stock/items/{helm}"));
        Assert.False(asCust.GetProperty("item").TryGetProperty("avgCost", out _)); Assert.False(asCust.GetProperty("movements")[0].TryGetProperty("cost", out _));
        await Ok(await cust.Post("/api/stock/receive", new { itemId = helm, locationId = w.Site, qty = 1, unitCost = 1 })); // the price is ignored for someone who can't see costs
        Assert.Equal(60000m, (await Ok(await w.Mgr.Get($"/api/stock/items/{helm}"))).GetProperty("item").GetProperty("avgCost").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Post("/api/stock/adjust", new { itemId = helm, locationId = w.Site, countedQty = 0, reason = "Tidak boleh" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Post("/api/stock/items", new { code = "ATK-" + P(), name = "Pulpen", group = "ATK", unit = "pcs" })).StatusCode);

        // the ledger is a record, and stock can't go below zero even past the application
        await Assert.ThrowsAnyAsync<Exception>(() => _seed.Db(db => db.Database.ExecuteSqlRawAsync("UPDATE stock_movements SET qty = 1 WHERE item_id = {0}", helm)));
        await Assert.ThrowsAnyAsync<Exception>(() => _seed.Db(db => db.Database.ExecuteSqlRawAsync("UPDATE stock_balances SET qty = -1 WHERE item_id = {0}", helm)));

        // reports: on hand per location and what was handed out, money only for those who may see it
        var onHand = await Ok(await w.Mgr.Get("/api/reports/stock"));
        Assert.Contains("value", onHand.GetProperty("columns").EnumerateArray().Select(c => c.GetString()));
        var (auditor, _) = await LoginIn(w.Tenant, "security_auditor");
        var usage = await Ok(await auditor.Get("/api/reports/stock-usage"));
        Assert.Equal(2, usage.GetProperty("rows").GetArrayLength());
        Assert.Contains("value", (await Ok(await auditor.Get("/api/reports/stock"))).GetProperty("columns").EnumerateArray().Select(c => c.GetString())); // the auditor role may see cost
    }

    [Fact]
    public async Task Concurrent_issues_never_take_more_than_there_is()
    {
        var w = await NewWorld(); var (_, wu) = await LoginIn(w.Tenant, "user");
        var gloves = await NewItem(w.Mgr, "APD-GLV-" + P(), "Sarung tangan kerja", "APD", "pasang", 0);
        await Ok(await w.Mgr.Post("/api/stock/receive", new { itemId = gloves, locationId = w.Site, qty = 5 }));
        var runs = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => w.Mgr.Post("/api/stock/issue", new { itemId = gloves, locationId = w.Site, qty = 1, toUserId = wu.Id })));
        Assert.Equal(5, runs.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(3, runs.Count(r => r.StatusCode == (HttpStatusCode)422));
        Assert.Equal(0m, (await Ok(await w.Mgr.Get($"/api/stock/items/{gloves}"))).GetProperty("item").GetProperty("onHand").GetDecimal());
    }

    [Fact]
    public async Task Falling_below_the_reorder_level_tells_the_people_who_hand_out_stock_once()
    {
        var w = await NewWorld(); var (_, wu) = await LoginIn(w.Tenant, "user");
        var (_, custUser) = await LoginIn(w.Tenant, "asset_custodian");
        var paper = await NewItem(w.Mgr, "ATK-A4-" + P(), "Kertas A4 70gsm", "ATK", "rim", 10);
        Assert.True((await Ok(await w.Mgr.Get($"/api/stock/items/{paper}"))).GetProperty("item").GetProperty("low").GetBoolean()); // nothing yet

        await Ok(await w.Mgr.Post("/api/stock/receive", new { itemId = paper, locationId = w.Site, qty = 12 }));
        await Ok(await w.Mgr.Post("/api/stock/issue", new { itemId = paper, locationId = w.Site, qty = 3, costCenterId = w.Cc }));
        var mail = await _seed.Mail.WaitFor(custUser.Email, "Low stock");
        Assert.Contains("9 rim", mail.Text);
        var before = _seed.Mail.Sent.Count(m => m.To == custUser.Email && m.Subject.Contains("Low stock"));
        await Ok(await w.Mgr.Post("/api/stock/issue", new { itemId = paper, locationId = w.Site, qty = 1, costCenterId = w.Cc }));
        await Task.Delay(400);
        Assert.Equal(before, _seed.Mail.Sent.Count(m => m.To == custUser.Email && m.Subject.Contains("Low stock"))); // still low: no second note

        var list = await Ok(await w.Mgr.Get("/api/stock/items?low=true"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var sum = await Ok(await w.Mgr.Get("/api/stock/summary"));
        Assert.Equal(1, sum.GetProperty("low").GetInt32()); Assert.Contains("ATK", sum.GetProperty("groups").EnumerateArray().Select(g => g.GetString()));
        Assert.Equal(1, (await Ok(await w.Mgr.Get("/api/analytics/overview"))).GetProperty("stock").GetProperty("low").GetInt32());

        // restocked, then low again: a new note
        await Ok(await w.Mgr.Post("/api/stock/receive", new { itemId = paper, locationId = w.Site, qty = 10 }));
        Assert.Equal(0, (await Ok(await w.Mgr.Get("/api/stock/summary"))).GetProperty("low").GetInt32());
        await Ok(await w.Mgr.Post("/api/stock/issue", new { itemId = paper, locationId = w.Site, qty = 10, toUserId = wu.Id }));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (_seed.Mail.Sent.Count(m => m.To == custUser.Email && m.Subject.Contains("Low stock")) == before && sw.ElapsedMilliseconds < 15000) await Task.Delay(50);
        Assert.Equal(before + 1, _seed.Mail.Sent.Count(m => m.To == custUser.Email && m.Subject.Contains("Low stock")));

        // an item with stock can't be archived
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/stock/items/{paper}/archive", new { })).StatusCode);
        await Ok(await w.Mgr.Post("/api/stock/adjust", new { itemId = paper, locationId = w.Site, countedQty = 0, reason = "Sisa rusak kena air" }));
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/stock/items/{paper}/archive", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post("/api/stock/receive", new { itemId = paper, locationId = w.Site, qty = 1 })).StatusCode);
    }
}
