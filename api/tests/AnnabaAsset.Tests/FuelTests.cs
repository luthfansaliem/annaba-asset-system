using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>
/// The fuel (BBM) log per vehicle (docs/asset-management/09-feature-notes.md, "BBM"): who may log, costs hidden without assets.view_cost, the odometer order,
/// km per litre, a fill that moves the meter (so km services fall due), receipts, voids and the report. Each test runs in its own organisation.
/// </summary>
[Collection("db")]
public sealed class FuelTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static string Prefix() => "F" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(Guid Tenant, TestBrowser Mgr, Guid Cat);

    private async Task<(TestBrowser b, User u)> LoginIn(Guid tenant, string role)
    {
        var email = $"fu{Guid.NewGuid():N}@test.local";
        User? made = null;
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Fuel " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); made = u; return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return (b, made!);
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "fu" + tenant.ToString("N")[..8], Name = "Fuel org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var (mgr, _) = await LoginIn(tenant, "asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Light vehicles", codePrefix = Prefix() }));
        return new World(tenant, mgr, cat);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<Guid> NewCar(World w, string name, decimal? km)
    {
        var id = await Created(await w.Mgr.Post("/api/assets", new { name, categoryId = w.Cat, status = "InStock" }));
        if (km is not null) Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{id}/meter", new { value = km, unit = "Km" })).StatusCode);
        return id;
    }
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var r = await call; Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}"); return await r.Body();
    }
    private static async Task<string?> Field(HttpResponseMessage res, string name)
    {
        Assert.True((HttpStatusCode)422 == res.StatusCode, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
        var b = await res.Body(); return b.GetProperty("error").TryGetProperty("fields", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.GetString() : null;
    }
    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    [Fact]
    public async Task The_driver_logs_fuel_with_km_per_litre_costs_hidden_receipts_voids_and_a_report()
    {
        var w = await NewWorld(); var car = await NewCar(w, "Toyota Avanza KT 1500 GA", 30000);
        var (driver, du) = await LoginIn(w.Tenant, "user"); var (stranger, _) = await LoginIn(w.Tenant, "user");
        var url = $"/api/assets/{car}/fuel";

        // only the holder, or the people who manage vehicles, may log fuel; someone else can't even see the log
        var fill = new { filledOn = D(Today), litres = 40, amount = 400000, odometerKm = 30000, station = "SPBU 64.751.01" };
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.Post(url, fill)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get(url)).StatusCode);
        var version = (await Ok(w.Mgr.Get($"/api/assets/{car}"))).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{car}/check-out", new { holderUserId = du.Id, version })).StatusCode);
        Assert.True((await Ok(driver.Get(url))).GetProperty("canAdd").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.Post(url, fill)).StatusCode);

        Assert.NotNull(await Field(await driver.Post(url, new { filledOn = D(Today), litres = 0, amount = 1, odometerKm = 30000 }), "litres"));
        Assert.NotNull(await Field(await driver.Post(url, new { filledOn = D(Today), litres = 10.555, amount = 1, odometerKm = 30000 }), "litres"));
        Assert.NotNull(await Field(await driver.Post(url, new { filledOn = D(Today.AddDays(5)), litres = 10, amount = 1, odometerKm = 30000 }), "filledOn"));
        Assert.NotNull(await Field(await driver.Post(url, new { filledOn = D(Today), litres = 10, odometerKm = 30000 }), "amount"));
        Assert.NotNull(await Field(await driver.Post(url, new { filledOn = D(Today), litres = 10, amount = 1, odometerKm = 30000, currency = "RUPIAH" }), "currency"));

        var r1 = await driver.Post(url, fill); Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        var e1 = await r1.Body();
        Assert.False(e1.TryGetProperty("amount", out _)); // the driver can't see costs
        Assert.Equal(JsonValueKind.Null, e1.GetProperty("kmPerLitre").ValueKind);

        // a later fill at a higher odometer gives km per litre, and moves the meter on
        var e2 = await (await driver.Post(url, new { filledOn = D(Today), litres = 25.5, amount = 255000, odometerKm = 30306, station = "SPBU 64.751.02" })).Body();
        Assert.Equal(306m, e2.GetProperty("kmSinceLast").GetDecimal()); Assert.Equal(12m, e2.GetProperty("kmPerLitre").GetDecimal());
        var meter = await Ok(w.Mgr.Get($"/api/assets/{car}/meter"));
        Assert.Equal(30306m, meter.GetProperty("value").GetDecimal());
        Assert.StartsWith("Fuel fill", meter.GetProperty("readings")[0].GetProperty("note").GetString());
        Assert.NotNull(await Field(await driver.Post(url, new { filledOn = D(Today), litres = 10, amount = 1, odometerKm = 30100 }), "odometerKm")); // can't go back

        // the manager sees the costs and the totals
        var log = await Ok(w.Mgr.Get(url));
        Assert.Equal(2, log.GetProperty("entries").GetArrayLength()); Assert.Equal(65.5m, log.GetProperty("totalLitres").GetDecimal());
        Assert.Equal(12m, log.GetProperty("kmPerLitre").GetDecimal()); Assert.Equal(306m, log.GetProperty("kmDriven").GetDecimal());
        Assert.Equal(655000m, log.GetProperty("totals")[0].GetProperty("total").GetDecimal());
        Assert.Equal(400000m, log.GetProperty("entries").EnumerateArray().Single(x => Id(x) == Id(e1)).GetProperty("amount").GetDecimal());
        var driverLog = await Ok(driver.Get(url));
        Assert.False(driverLog.TryGetProperty("totals", out _)); Assert.False(driverLog.GetProperty("canVoid").GetBoolean());

        // a receipt photo: checked like any file, kept off the asset's file list, readable by the driver and the managers only
        var png = Png();
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(stranger, Id(e1), png, "struk.png")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await Upload(driver, Id(e1), "<html>"u8.ToArray(), "struk.html")).StatusCode);
        var withReceipt = await Upload(driver, Id(e1), png, "struk.png"); Assert.Equal(HttpStatusCode.OK, withReceipt.StatusCode);
        Assert.True((await withReceipt.Body()).GetProperty("hasReceipt").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await Upload(driver, Id(e1), png, "struk2.png")).StatusCode);
        var got = await driver.Get($"/api/fuel/{Id(e1)}/receipt"); Assert.Equal(HttpStatusCode.OK, got.StatusCode); Assert.Equal("image/png", got.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/fuel/{Id(e1)}/receipt")).StatusCode);
        Assert.Equal(0, (await Ok(w.Mgr.Get($"/api/assets/{car}/files"))).GetArrayLength());
        var receiptFile = await _seed.Db(db => db.FuelEntries.IgnoreQueryFilters().Where(f => f.Id == Id(e1)).Select(f => f.ReceiptAttachmentId!.Value).FirstAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.SendAsync(HttpMethod.Delete, $"/api/files/{receiptFile}")).StatusCode); // stays with its fill

        // a wrong entry is voided with a reason (managers only) and drops out of the figures
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.Post($"/api/fuel/{Id(e2)}/void", new { reason = "Salah ketik" })).StatusCode);
        Assert.NotNull(await Field(await w.Mgr.Post($"/api/fuel/{Id(e2)}/void", new { reason = "" }), "reason"));
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"/api/fuel/{Id(e2)}/void", new { reason = "Salah ketik liter" })).StatusCode);
        var after = await Ok(w.Mgr.Get(url));
        Assert.Equal(40m, after.GetProperty("totalLitres").GetDecimal()); Assert.Equal(JsonValueKind.Null, after.GetProperty("kmPerLitre").ValueKind);
        Assert.True(after.GetProperty("entries").EnumerateArray().Single(x => Id(x) == Id(e2)).GetProperty("voided").GetBoolean());
        Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post(url, new { filledOn = D(Today), litres = 30, amount = 300000, odometerKm = 30360 })).StatusCode);
        var events = (await Ok(w.Mgr.Get($"/api/assets/{car}/events"))).EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToList();
        Assert.Contains("fuel_added", events); Assert.Contains("fuel_voided", events);
        var audit = await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(a => a.TenantId == w.Tenant && a.Action.StartsWith("asset.fuel_")).Select(a => a.Action).ToListAsync());
        Assert.Contains("asset.fuel_add", audit); Assert.Contains("asset.fuel_receipt", audit); Assert.Contains("asset.fuel_void", audit);

        // the report: km per litre for everyone who reads reports, the money only for those who see costs
        var (auditor, _) = await LoginIn(w.Tenant, "security_auditor");   // sees costs
        var (custodian, _) = await LoginIn(w.Tenant, "asset_custodian"); // doesn't
        var q = $"from={D(Today.AddDays(-7))}&to={D(Today)}";
        var withCost = await Ok(auditor.Get($"/api/reports/fuel?{q}"));
        Assert.Contains("amount", withCost.GetProperty("columns").EnumerateArray().Select(c => c.GetString()));
        var row = Assert.Single(withCost.GetProperty("rows").EnumerateArray());
        static decimal Num(JsonElement c) => decimal.Parse(c.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(2m, Num(row[2])); Assert.Equal(70m, Num(row[3])); Assert.Equal(360m, Num(row[4])); Assert.Equal(12m, Num(row[5]));
        Assert.Equal("IDR", row[6].GetString()); Assert.Equal(700000m, Num(row[7])); Assert.Equal(1944.44m, Num(row[8]));
        var noCost = await Ok(custodian.Get($"/api/reports/fuel?{q}"));
        Assert.DoesNotContain("amount", noCost.GetProperty("columns").EnumerateArray().Select(c => c.GetString()));
        var csv = await auditor.Get($"/api/reports/fuel/csv?{q}");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode); Assert.Contains("km_per_litre", await csv.Content.ReadAsStringAsync());
        Assert.Equal(2, (await Ok(w.Mgr.Get($"/api/fuel?assetId={car}"))).GetProperty("total").GetInt32()); // the two live fills
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.Get("/api/fuel")).StatusCode); // the list across vehicles needs assets.read
    }

    [Fact]
    public async Task Fills_fit_the_odometer_order_a_fill_today_triggers_a_km_service_and_only_km_vehicles_take_fuel()
    {
        var w = await NewWorld();
        var genset = await NewCar(w, "Genset 250 kVA", null);
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{genset}/meter", new { value = 1200, unit = "Hours" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/assets/{genset}/fuel", new { filledOn = D(Today), litres = 100, amount = 680000, odometerKm = 1200 })).StatusCode);
        var noMeter = await NewCar(w, "Mitsubishi Triton (new)", null);
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.Post($"/api/assets/{noMeter}/fuel", new { filledOn = D(Today), litres = 40, amount = 400000, odometerKm = 10 })).StatusCode);

        var car = await NewCar(w, "Toyota Hilux DD 1234 GA", 20000);
        var url = $"/api/assets/{car}/fuel";
        // older fills can be logged from receipts, in any order, as long as the odometer fits between the fills around them
        Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post(url, new { filledOn = D(Today.AddDays(-14)), litres = 50, amount = 340000, odometerKm = 19000 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post(url, new { filledOn = D(Today.AddDays(-2)), litres = 50, amount = 340000, odometerKm = 19900 })).StatusCode);
        Assert.NotNull(await Field(await w.Mgr.Post(url, new { filledOn = D(Today.AddDays(-7)), litres = 40, amount = 272000, odometerKm = 19950 }), "odometerKm")); // above the later one
        Assert.NotNull(await Field(await w.Mgr.Post(url, new { filledOn = D(Today.AddDays(-7)), litres = 40, amount = 272000, odometerKm = 18900 }), "odometerKm")); // below the earlier one
        Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post(url, new { filledOn = D(Today.AddDays(-7)), litres = 40, amount = 272000, odometerKm = 19450 })).StatusCode);
        Assert.Equal(20000m, (await Ok(w.Mgr.Get($"/api/assets/{car}/meter"))).GetProperty("value").GetDecimal()); // past fills don't touch the meter

        // a km service due at 20,500 (raised 100 km ahead): a fill logged today at 20,420 is a meter reading, so the work order is raised at once
        Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post("/api/maintenance-schedules", new { assetId = car, title = "Servis 500 km", everyDays = 180, firstDueDate = D(Today.AddDays(180)), everyMeter = 500, leadMeter = 100 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await w.Mgr.Post(url, new { filledOn = D(Today), litres = 45, amount = 306000, odometerKm = 20420, station = "SPBU Sangatta" })).StatusCode);
        Assert.Equal(20420m, (await Ok(w.Mgr.Get($"/api/assets/{car}/meter"))).GetProperty("value").GetDecimal());
        var wo = Assert.Single((await Ok(w.Mgr.Get($"/api/work-orders?assetId={car}&view=all"))).GetProperty("data").EnumerateArray());
        Assert.Equal("Preventive", wo.GetProperty("kind").GetString());

        // km per litre over the whole log: (20,420 − 19,000) / (50 + 40 + 45)
        var log = await Ok(w.Mgr.Get(url));
        Assert.Equal(1420m, log.GetProperty("kmDriven").GetDecimal()); Assert.Equal(10.52m, log.GetProperty("kmPerLitre").GetDecimal());
    }

    private static byte[] Png(int w = 64, int h = 64, int pad = 100)
    {
        var b = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        b.AddRange(BitConverter.GetBytes(w).Reverse()); b.AddRange(BitConverter.GetBytes(h).Reverse()); b.AddRange(new byte[] { 8, 6, 0, 0, 0 }); b.AddRange(new byte[pad]); return [.. b];
    }
    private static async Task<HttpResponseMessage> Upload(TestBrowser b, Guid fuelId, byte[] bytes, string name)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/fuel/{fuelId}/receipt?name={Uri.EscapeDataString(name)}") { Content = new ByteArrayContent(bytes) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        req.Headers.Add("X-Internal-Proxy-Key", ApiFactory.ProxyKey); req.Headers.Add("X-Forwarded-For", b.Ip); req.Headers.Add("Origin", ApiFactory.Origin);
        if (b.CookieValue is not null) req.Headers.Add("Cookie", $"sid={b.CookieValue}");
        if (b.CsrfToken is not null) req.Headers.Add("X-CSRF-Token", b.CsrfToken);
        return await b.Http.SendAsync(req);
    }
}
