using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>
/// Vehicles and other metered assets (docs/asset-management/09-feature-notes.md, "Kendaraan"): odometer / hour-meter readings, schedules by km or hours
/// (whichever comes first with the date), and documents with an end date (STNK, tax, KIR, insurance) with their reminders.
/// Each test runs in its own organisation so counts and reminders never mix with other tests.
/// </summary>
[Collection("db")]
public sealed class VehicleTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static string Prefix() => "V" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(Guid Tenant, TestBrowser Mgr, Guid Cat);

    private async Task<(TestBrowser b, User u)> LoginIn(Guid tenant, string role)
    {
        var email = $"vh{Guid.NewGuid():N}@test.local";
        User? made = null;
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Vehicle " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); made = u; return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return (b, made!);
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "vh" + tenant.ToString("N")[..8], Name = "Vehicle org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var (mgr, _) = await LoginIn(tenant, "asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Light vehicles", codePrefix = Prefix() }));
        return new World(tenant, mgr, cat);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<Guid> NewAsset(World w, string name) => await Created(await w.Mgr.Post("/api/assets", new { name, categoryId = w.Cat, status = "InStock" }));
    private static async Task<JsonElement> Get(TestBrowser b, string url) { var r = await b.Get(url); Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync()); return await r.Body(); }
    private static async Task<int> Version(TestBrowser b, Guid id) => (await Get(b, $"/api/assets/{id}")).GetProperty("version").GetInt32();
    private static async Task<JsonElement> Read(TestBrowser b, Guid asset, object body)
    {
        var r = await b.Post($"/api/assets/{asset}/meter", body); Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync()); return await r.Body();
    }
    private static async Task<string?> Field(HttpResponseMessage res, string name)
    {
        Assert.Equal((HttpStatusCode)422, res.StatusCode);
        var b = await res.Body(); return b.GetProperty("error").TryGetProperty("fields", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.GetString() : null;
    }

    [Fact]
    public async Task The_first_reading_fixes_the_unit_readings_only_go_up_and_the_holder_may_record_them()
    {
        var w = await NewWorld(); var car = await NewAsset(w, "Toyota Hilux B 1234 XYZ");
        Assert.Equal("None", (await Get(w.Mgr, $"/api/assets/{car}/meter")).GetProperty("unit").GetString());
        Assert.NotNull(await Field(await w.Mgr.Post($"/api/assets/{car}/meter", new { value = 12000 }), "unit"));            // first reading must say km or hours
        Assert.NotNull(await Field(await w.Mgr.Post($"/api/assets/{car}/meter", new { value = 12000, unit = "Miles" }), "unit"));

        var first = await Read(w.Mgr, car, new { value = 12000, unit = "Km" });
        Assert.Equal("Km", first.GetProperty("meter").GetProperty("unit").GetString());
        Assert.Equal(12000m, first.GetProperty("meter").GetProperty("value").GetDecimal());

        Assert.NotNull(await Field(await w.Mgr.Post($"/api/assets/{car}/meter", new { value = 11000 }), "value"));            // going down
        Assert.NotNull(await Field(await w.Mgr.Post($"/api/assets/{car}/meter", new { value = 11000, meterReplaced = true }), "note")); // replaced needs a reason
        Assert.NotNull(await Field(await w.Mgr.Post($"/api/assets/{car}/meter", new { value = 12500.25 }), "value"));         // one decimal at most
        Assert.NotNull(await Field(await w.Mgr.Post($"/api/assets/{car}/meter", new { value = 12500, unit = "Hours" }), "unit")); // the unit is fixed
        Assert.NotNull(await Field(await w.Mgr.Post($"/api/assets/{car}/meter", new { value = 12500, readAt = fx.Clock.UtcNow.AddDays(-3) }), "readAt")); // older than the latest

        // the driver who holds the car logs the odometer; someone else without rights may not, nor even see it
        var (driver, du) = await LoginIn(w.Tenant, "user"); var (other, _) = await LoginIn(w.Tenant, "user");
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{car}/check-out", new { holderUserId = du.Id, version = await Version(w.Mgr, car) })).StatusCode);
        var byDriver = await Read(driver, car, new { value = 12650.5 });
        Assert.Equal(12650.5m, byDriver.GetProperty("meter").GetProperty("value").GetDecimal());
        Assert.True(byDriver.GetProperty("meter").GetProperty("canRecord").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.Post($"/api/assets/{car}/meter", new { value = 12700 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Get($"/api/assets/{car}/meter")).StatusCode);
        var mine = (await Get(driver, "/api/me/assets")).EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == car);
        Assert.Equal("Km", mine.GetProperty("meterUnit").GetString()); Assert.Equal(12650.5m, mine.GetProperty("meterValue").GetDecimal());

        // a replaced odometer starts again lower, with the reason on the record
        var replaced = await Read(w.Mgr, car, new { value = 15, meterReplaced = true, note = "Odometer replaced after cluster failure" });
        var readings = replaced.GetProperty("meter").GetProperty("readings");
        Assert.Equal(3, readings.GetArrayLength()); Assert.True(readings[0].GetProperty("meterReplaced").GetBoolean());
        var events = (await Get(w.Mgr, $"/api/assets/{car}/events")).EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToList();
        Assert.Contains("meter_read", events); Assert.Contains("meter_replaced", events);

        // readings are a record: the database refuses to change them
        await Assert.ThrowsAnyAsync<Exception>(() => _seed.Db(db => db.Database.ExecuteSqlRawAsync("UPDATE asset_meter_readings SET value = 0 WHERE asset_id = {0}", car)));
    }

    [Fact]
    public async Task A_km_schedule_raises_work_when_the_odometer_gets_there_and_restarts_the_months()
    {
        var w = await NewWorld(); var car = await NewAsset(w, "Mitsubishi Triton B 9876 ABC");
        var noMeter = await w.Mgr.Post("/api/maintenance-schedules", new { assetId = car, title = "Service 5,000 km", everyDays = 180, firstDueDate = D(Today.AddDays(180)), everyMeter = 5000 });
        Assert.NotNull(await Field(noMeter, "everyMeter")); // no reading yet

        await Read(w.Mgr, car, new { value = 10000, unit = "Km" });
        Assert.NotNull(await Field(await w.Mgr.Post("/api/maintenance-schedules", new { assetId = car, title = "Bad lead", everyDays = 180, firstDueDate = D(Today.AddDays(180)), everyMeter = 5000, leadMeter = 5000 }), "leadMeter"));
        var sid = await Created(await w.Mgr.Post("/api/maintenance-schedules", new { assetId = car, title = "Service 5,000 km", everyDays = 180, firstDueDate = D(Today.AddDays(180)), everyMeter = 5000, leadMeter = 500, checklist = new[] { "Change engine oil", "Replace oil filter" } }));
        JsonElement Sched(JsonElement list) => list.EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == sid);
        var s0 = Sched(await Get(w.Mgr, $"/api/maintenance-schedules?assetId={car}"));
        Assert.Equal(15000m, s0.GetProperty("nextDueMeter").GetDecimal()); Assert.Equal("Km", s0.GetProperty("meterUnit").GetString());

        Assert.Equal(0, (await Read(w.Mgr, car, new { value = 14000 })).GetProperty("workOrdersCreated").GetInt32());
        Assert.Equal(1, (await Read(w.Mgr, car, new { value = 14600 })).GetProperty("workOrdersCreated").GetInt32()); // inside the 500 km lead

        var orders = (await Get(w.Mgr, $"/api/work-orders?assetId={car}&view=all")).GetProperty("data");
        var wo = Assert.Single(orders.EnumerateArray());
        Assert.Equal("Preventive", wo.GetProperty("kind").GetString()); Assert.Equal(D(Today.AddDays(7)), wo.GetProperty("dueDate").GetString());
        var detail = await Get(w.Mgr, $"/api/work-orders/{wo.GetProperty("id").GetGuid()}");
        Assert.Contains("15,000 km", detail.GetProperty("description").GetString()); Assert.Equal(2, detail.GetProperty("checklist").GetArrayLength());

        var s1 = Sched(await Get(w.Mgr, $"/api/maintenance-schedules?assetId={car}"));
        Assert.Equal(20000m, s1.GetProperty("nextDueMeter").GetDecimal());
        Assert.Equal(D(Today.AddDays(7 + 180)), s1.GetProperty("nextDueDate").GetString()); // the km came first, so the months start again

        // nothing more until the next 5,000 km, however often it runs
        Assert.Equal(0, (await Read(w.Mgr, car, new { value = 14700 })).GetProperty("workOrdersCreated").GetInt32());
        Assert.Equal(0, (await (await w.Mgr.Post("/api/maintenance-schedules/generate", new { })).Body()).GetProperty("created").GetInt32());

        // the next interval comes round while the first order is still open: no second order, but the schedule moves on
        Assert.Equal(0, (await Read(w.Mgr, car, new { value = 19600 })).GetProperty("workOrdersCreated").GetInt32());
        Assert.Equal(25000m, Sched(await Get(w.Mgr, $"/api/maintenance-schedules?assetId={car}")).GetProperty("nextDueMeter").GetDecimal());

        // a new odometer keeps the distance that was left
        await Read(w.Mgr, car, new { value = 100, meterReplaced = true, note = "Cluster replaced" });
        Assert.Equal(5500m, Sched(await Get(w.Mgr, $"/api/maintenance-schedules?assetId={car}")).GetProperty("nextDueMeter").GetDecimal());
    }

    [Fact]
    public async Task When_the_date_comes_first_the_km_start_again_from_the_current_reading()
    {
        var w = await NewWorld(); var genset = await NewAsset(w, "Genset 250 kVA");
        await Read(w.Mgr, genset, new { value = 1200, unit = "Hours" });
        var sid = await Created(await w.Mgr.Post("/api/maintenance-schedules", new { assetId = genset, title = "Service 250 hours", everyDays = 30, leadDays = 7, firstDueDate = D(Today.AddDays(3)), everyMeter = 250 }));
        // within the lead time by date, so it was raised when the schedule was saved
        var wo = Assert.Single((await Get(w.Mgr, $"/api/work-orders?assetId={genset}&view=all")).GetProperty("data").EnumerateArray());
        Assert.Equal(D(Today.AddDays(3)), wo.GetProperty("dueDate").GetString());
        var s = (await Get(w.Mgr, $"/api/maintenance-schedules?assetId={genset}")).EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == sid);
        Assert.Equal(D(Today.AddDays(33)), s.GetProperty("nextDueDate").GetString());
        Assert.Equal(1450m, s.GetProperty("nextDueMeter").GetDecimal());

        // switching the meter part off clears it
        var off = await w.Mgr.SendAsync(HttpMethod.Put, $"/api/maintenance-schedules/{sid}", new { title = "Service monthly", everyDays = 30, version = s.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await off.Body()).GetProperty("nextDueMeter").ValueKind);
    }

    [Fact]
    public async Task Documents_with_an_end_date_are_listed_reminded_once_renewed_and_removed()
    {
        var w = await NewWorld(); var car = await NewAsset(w, "Toyota Avanza B 5555 GA");
        var (driver, du) = await LoginIn(w.Tenant, "user");
        Assert.Equal(HttpStatusCode.OK, (await w.Mgr.Post($"/api/assets/{car}/check-out", new { holderUserId = du.Id, version = await Version(w.Mgr, car) })).StatusCode);
        var url = $"/api/assets/{car}/renewals";

        Assert.NotNull(await Field(await w.Mgr.Post(url, new { kind = "Other", expiresOn = D(Today.AddDays(10)) }), "title"));
        Assert.NotNull(await Field(await w.Mgr.Post(url, new { kind = "Passport", expiresOn = D(Today.AddDays(10)) }), "kind"));
        Assert.NotNull(await Field(await w.Mgr.Post(url, new { kind = "Insurance" }), "expiresOn"));
        Assert.NotNull(await Field(await w.Mgr.Post(url, new { kind = "Insurance", expiresOn = D(Today.AddDays(10)), remindDaysBefore = 400 }), "remindDaysBefore"));
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.Post(url, new { kind = "Insurance", expiresOn = D(Today.AddDays(10)) })).StatusCode);

        var stnk = await (await w.Mgr.Post(url, new { kind = "Registration", number = "B 5555 GA", expiresOn = D(Today.AddDays(20)), remindDaysBefore = 30 })).Body();
        Assert.Equal("DueSoon", stnk.GetProperty("state").GetString()); Assert.Equal(20, stnk.GetProperty("daysLeft").GetInt32());
        var ins = await (await w.Mgr.Post(url, new { kind = "Insurance", number = "POL-778", expiresOn = D(Today.AddDays(-2)) })).Body();
        Assert.Equal("Expired", ins.GetProperty("state").GetString());
        var kir = await (await w.Mgr.Post(url, new { kind = "Inspection", expiresOn = D(Today.AddDays(200)) })).Body();
        Assert.Equal("Ok", kir.GetProperty("state").GetString());

        Assert.Equal(2, (await Get(w.Mgr, "/api/renewals?view=due")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Get(w.Mgr, "/api/renewals?view=expired")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Get(w.Mgr, "/api/renewals?view=all&q=pol-77")).GetProperty("total").GetInt32()); // by policy number
        var sum = await Get(w.Mgr, "/api/renewals/summary");
        Assert.Equal(1, sum.GetProperty("expired").GetInt32()); Assert.Equal(1, sum.GetProperty("dueSoon").GetInt32()); Assert.Equal(3, sum.GetProperty("total").GetInt32());
        var overview = await Get(w.Mgr, "/api/analytics/overview");
        Assert.Equal(1, overview.GetProperty("renewals").GetProperty("expired").GetInt32());
        Assert.Equal(2, (await Get(driver, "/api/analytics/overview")).GetProperty("mine").GetProperty("renewalsDue").GetInt32());
        Assert.False((await Get(driver, "/api/analytics/overview")).TryGetProperty("renewals", out _)); // org-wide figures need assets.read
        var mine = (await Get(driver, "/api/me/assets")).EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == car);
        Assert.Equal("Insurance", mine.GetProperty("nextRenewalKind").GetString());

        // reminders: once per end date, to the people who manage assets and to the driver
        Assert.Equal(2, (await (await w.Mgr.Post("/api/renewals/remind", new { })).Body()).GetProperty("reminded").GetInt32());
        var mgrEmail = await _seed.Db(db => db.Users.IgnoreQueryFilters().Where(u => u.TenantId == w.Tenant && u.Name == "Vehicle asset_manager").Select(u => u.Email).FirstAsync());
        var list = await _seed.Mail.WaitFor(mgrEmail, "to renew");
        Assert.Contains("B 5555 GA", list.Text); Assert.Contains("POL-778", list.Text); Assert.DoesNotContain("Roadworthiness", list.Text);
        await _seed.Mail.WaitFor(du.Email, "needs renewing");
        Assert.Equal(0, (await (await w.Mgr.Post("/api/renewals/remind", new { })).Body()).GetProperty("reminded").GetInt32());

        // renewing moves the date on and keeps the old one on the timeline; a stale edit is refused
        var renewed = await w.Mgr.SendAsync(HttpMethod.Put, $"{url}/{stnk.GetProperty("id").GetGuid()}", new { kind = "Registration", number = "B 5555 GA", expiresOn = D(Today.AddDays(385)), remindDaysBefore = 30, version = stnk.GetProperty("version").GetInt32() + 1 });
        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode); // the reminder bumped the version once
        Assert.Equal("Ok", (await renewed.Body()).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await w.Mgr.SendAsync(HttpMethod.Put, $"{url}/{stnk.GetProperty("id").GetGuid()}", new { kind = "Registration", expiresOn = D(Today.AddDays(30)), version = stnk.GetProperty("version").GetInt32() })).StatusCode);
        var ev = (await Get(w.Mgr, $"/api/assets/{car}/events")).EnumerateArray().First(e => e.GetProperty("type").GetString() == "document_renewed");
        Assert.Contains($"{D(Today.AddDays(20))} → {D(Today.AddDays(385))}", ev.GetProperty("reason").GetString());

        // removing needs a reason and hides it
        Assert.NotNull(await Field(await w.Mgr.Post($"{url}/{ins.GetProperty("id").GetGuid()}/remove", new { reason = "" }), "reason"));
        Assert.Equal(HttpStatusCode.NoContent, (await w.Mgr.Post($"{url}/{ins.GetProperty("id").GetGuid()}/remove", new { reason = "Policy moved to the fleet policy" })).StatusCode);
        Assert.Equal(2, (await Get(w.Mgr, url)).GetArrayLength());
        Assert.Equal(0, (await Get(w.Mgr, "/api/renewals?view=due")).GetProperty("total").GetInt32());

        // the report lists what ends within the window
        var (auditor, _) = await LoginIn(w.Tenant, "security_auditor");
        var report = await Get(auditor, "/api/reports/renewals?days=365");
        Assert.Equal(1, report.GetProperty("rows").GetArrayLength()); // the KIR; the STNK now ends in 385 days
        Assert.Equal("Roadworthiness test (KIR)", report.GetProperty("rows")[0][2].GetString());
    }
}
