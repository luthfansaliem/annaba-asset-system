using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>Work orders, checklists, costs, preventive schedules and the asset status that follows the work (PRD MNT-001…006).</summary>
[Collection("db")]
public sealed class MaintenanceTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "M" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
    private DateOnly Today => DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task<(TestBrowser b, User u)> As(string role)
    {
        var u = await _seed.UserAsync(role: role); var b = TestBrowser.Create(fx.Factory); await b.LoginAsync(u.Email, Seed.Password); return (b, u);
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private async Task<(TestBrowser mgr, Guid asset)> NewAsset(string status = "InStock")
    {
        var (mgr, _) = await As("asset_manager");
        var cat = await Created(await mgr.Post("/api/asset-categories", new { name = "Mnt " + Guid.NewGuid().ToString("N")[..6], codePrefix = Prefix() }));
        var id = await Created(await mgr.Post("/api/assets", new { name = "Compressor " + Guid.NewGuid().ToString("N")[..5], categoryId = cat, status }));
        return (mgr, id);
    }
    private static async Task<JsonElement> Get(TestBrowser b, string url) => await (await b.Get(url)).Body();
    private static async Task<string> AssetStatus(TestBrowser b, Guid id) => (await Get(b, $"/api/assets/{id}")).GetProperty("status").GetString()!;

    [Fact]
    public async Task Quick_ticks_on_different_steps_all_stick_even_when_sent_at_the_same_time()
    {
        var (mgr, asset) = await NewAsset(); var (tech, techUser) = await As("technician");
        var steps = Enumerable.Range(1, 6).Select(i => $"Step {i}").ToArray();
        var id = await Created(await mgr.Post("/api/work-orders", new { assetId = asset, title = "Many steps", priority = "Low", assignedTo = techUser.Id, checklist = steps }));
        Assert.Equal(HttpStatusCode.NoContent, (await tech.Post($"/api/work-orders/{id}/start", new { })).StatusCode);

        var results = await Task.WhenAll(Enumerable.Range(0, steps.Length).Select(i => tech.SendAsync(HttpMethod.Put, $"/api/work-orders/{id}/checklist", new { index = i, done = true })));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        var saved = (await Get(tech, $"/api/work-orders/{id}")).GetProperty("checklist").EnumerateArray().Select(s => s.GetProperty("done").GetBoolean()).ToList();
        Assert.All(saved, Assert.True);

        Assert.Equal((HttpStatusCode)422, (await tech.SendAsync(HttpMethod.Put, $"/api/work-orders/{id}/checklist", new { index = steps.Length, done = true })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await tech.SendAsync(HttpMethod.Put, $"/api/work-orders/{id}/checklist", new { index = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.SendAsync(HttpMethod.Put, $"/api/work-orders/{id}/checklist", new { index = 0, done = false })).StatusCode);
        Assert.False((await Get(tech, $"/api/work-orders/{id}")).GetProperty("checklist")[0].GetProperty("done").GetBoolean());
    }

    [Fact]
    public async Task A_corrective_order_runs_from_open_to_closed_and_the_asset_follows_the_work()
    {
        var (mgr, asset) = await NewAsset(); var (tech, techUser) = await As("technician");
        var res = await mgr.Post("/api/work-orders", new { assetId = asset, title = "Compressor rattles", description = "Loud noise at start", priority = "High", dueDate = D(Today.AddDays(3)), assignedTo = techUser.Id, checklist = new[] { "Inspect belt", "Replace filter" } });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var wo = await res.Body(); var id = wo.GetProperty("id").GetGuid();
        Assert.Equal("Assigned", wo.GetProperty("status").GetString()); Assert.Matches(@"^WO-\d{4}-\d{6}$", wo.GetProperty("number").GetString()!); Assert.Equal("Corrective", wo.GetProperty("kind").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await tech.Post($"/api/work-orders/{id}/start", new { })).StatusCode);
        Assert.Equal("InMaintenance", await AssetStatus(mgr, asset));
        Assert.Equal(HttpStatusCode.Conflict, (await tech.Post($"/api/work-orders/{id}/start", new { })).StatusCode); // already started

        // completing needs a resolution and a finished checklist
        Assert.Equal((HttpStatusCode)422, (await tech.Post($"/api/work-orders/{id}/complete", new { resolution = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.Post($"/api/work-orders/{id}/complete", new { resolution = "Replaced the filter" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await tech.SendAsync(HttpMethod.Put, $"/api/work-orders/{id}/checklist", new { steps = new[] { new { text = "Something else", done = true }, new { text = "Replace filter", done = true } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.SendAsync(HttpMethod.Put, $"/api/work-orders/{id}/checklist", new { steps = new[] { new { text = "Inspect belt", done = true }, new { text = "Replace filter", done = true } } })).StatusCode);

        // costs: the technician records them, only people who may see costs can read the amounts
        Assert.Equal(HttpStatusCode.NoContent, (await tech.Post($"/api/work-orders/{id}/costs", new { kind = "Parts", description = "Air filter", amount = 250_000m })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.Post($"/api/work-orders/{id}/costs", new { kind = "Labor", description = "2 hours", amount = 100_000m, hours = 2m })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await tech.Post($"/api/work-orders/{id}/costs", new { kind = "Parts", description = "x", amount = -5 })).StatusCode);
        var seenByTech = await Get(tech, $"/api/work-orders/{id}");
        Assert.All(seenByTech.GetProperty("costs").EnumerateArray(), c => Assert.False(c.TryGetProperty("amount", out _)));
        Assert.False(seenByTech.TryGetProperty("costTotals", out _)); Assert.Equal(2m, seenByTech.GetProperty("totalHours").GetDecimal());
        var seenByMgr = await Get(mgr, $"/api/work-orders/{id}");
        Assert.Equal(350_000m, seenByMgr.GetProperty("costTotals")[0].GetProperty("total").GetDecimal());

        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/work-orders/{id}/close", new { })).StatusCode); // not completed yet
        Assert.Equal(HttpStatusCode.NoContent, (await tech.Post($"/api/work-orders/{id}/complete", new { resolution = "Replaced the filter and tightened the belt" })).StatusCode);
        Assert.Equal("InStock", await AssetStatus(mgr, asset));
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.Post($"/api/work-orders/{id}/close", new { })).StatusCode); // closing is a manager's call
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/work-orders/{id}/close", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.Post($"/api/work-orders/{id}/costs", new { kind = "Other", description = "late", amount = 1 })).StatusCode); // closed orders take no more costs

        var events = (await Get(mgr, $"/api/assets/{asset}/events")).EnumerateArray().Select(e => e.GetProperty("type").GetString()).ToArray();
        Assert.Contains("work_order", events); Assert.Equal(2, events.Count(e => e == "status_changed"));
        foreach (var action in new[] { "work_order.create", "work_order.start", "work_order.complete", "work_order.close", "work_order.cost" }) Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.Where(x => x.Action == action && x.TargetId == id.ToString()).ToListAsync()));
        // amounts never go into the audit trail
        Assert.All(await _seed.Db(db => db.AuditEvents.Where(x => x.Action == "work_order.cost" && x.TargetId == id.ToString()).Select(x => x.MetaJson).ToListAsync()), m => Assert.DoesNotContain("250000", m ?? ""));
    }

    [Fact]
    public async Task Permissions_validation_and_ownership_are_enforced()
    {
        var (mgr, asset) = await NewAsset(); var (tech, techUser) = await As("technician"); var (tech2, _) = await As("technician"); var (cust, _) = await As("asset_custodian"); var (plain, plainUser) = await As("user");
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Get("/api/work-orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Post("/api/work-orders", new { assetId = asset, title = "Nope nope" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cust.Get("/api/work-orders")).StatusCode);                                                           // custodians can read
        Assert.Equal(HttpStatusCode.Forbidden, (await cust.Post("/api/work-orders", new { assetId = asset, title = "Custodian order" })).StatusCode); // but not raise or manage
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.Post("/api/work-orders", new { assetId = asset, title = "Technician order" })).StatusCode);

        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/work-orders", new { assetId = asset, title = "x" })).StatusCode);                       // title
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/work-orders", new { title = "No asset here" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/work-orders", new { assetId = Guid.NewGuid(), title = "Ghost asset" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/work-orders", new { assetId = asset, title = "Bad priority", priority = "Whenever" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/work-orders", new { assetId = asset, title = "Assignee cannot work", assignedTo = plainUser.Id })).StatusCode); // no maintenance permission
        await mgr.Post($"/api/assets/{asset}/archive", new { reason = "Scrapped" });
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/work-orders", new { assetId = asset, title = "On archived asset" })).StatusCode);

        var (_, a2) = await NewAsset();
        var (mgr2, a3) = await NewAsset();
        var id = await Created(await mgr2.Post("/api/work-orders", new { assetId = a3, title = "Mine and only mine", assignedTo = techUser.Id }));
        Assert.Equal(HttpStatusCode.Forbidden, (await tech2.Post($"/api/work-orders/{id}/start", new { })).StatusCode);                              // assigned to someone else
        Assert.Equal(HttpStatusCode.Forbidden, (await tech2.Post($"/api/work-orders/{id}/costs", new { kind = "Other", description = "sneaky", amount = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.Post($"/api/work-orders/{id}/complete", new { resolution = "Done already" })).StatusCode);   // not started
        Assert.Equal(HttpStatusCode.NoContent, (await mgr2.Post($"/api/work-orders/{id}/assign", new { assignedTo = (Guid?)null })).StatusCode);        // unassign
        Assert.Equal("Open", (await Get(mgr2, $"/api/work-orders/{id}")).GetProperty("status").GetString());
        Assert.NotEqual(Guid.Empty, a2);
    }

    [Fact]
    public async Task Cancelling_work_in_progress_puts_the_asset_back_and_a_held_asset_stays_with_its_holder()
    {
        var (mgr, asset) = await NewAsset(); var (tech, tu) = await As("technician");
        var id = await Created(await mgr.Post("/api/work-orders", new { assetId = asset, title = "Check before the trip", assignedTo = tu.Id }));
        await tech.Post($"/api/work-orders/{id}/start", new { });
        Assert.Equal("InMaintenance", await AssetStatus(mgr, asset));
        Assert.Equal((HttpStatusCode)422, (await mgr.Post($"/api/work-orders/{id}/cancel", new { })).StatusCode);                                       // reason needed
        Assert.Equal(HttpStatusCode.NoContent, (await mgr.Post($"/api/work-orders/{id}/cancel", new { reason = "Not needed after all" })).StatusCode);
        Assert.Equal("InStock", await AssetStatus(mgr, asset));
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.Post($"/api/work-orders/{id}/cancel", new { reason = "Again again" })).StatusCode);

        // an asset that someone holds is serviced where it is: the status does not change
        var (mgr3, held) = await NewAsset(); var (_, holder) = await As("user");
        var v = (await Get(mgr3, $"/api/assets/{held}")).GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await mgr3.Post($"/api/assets/{held}/check-out", new { holderUserId = holder.Id, version = v })).StatusCode);
        var (t3, tu3) = await As("technician");
        var wo = await Created(await mgr3.Post("/api/work-orders", new { assetId = held, title = "Service on site", assignedTo = tu3.Id }));
        Assert.Equal(HttpStatusCode.NoContent, (await t3.Post($"/api/work-orders/{wo}/start", new { })).StatusCode);
        Assert.Equal("InUse", await AssetStatus(mgr3, held));
        Assert.Equal(HttpStatusCode.NoContent, (await t3.Post($"/api/work-orders/{wo}/complete", new { resolution = "Cleaned and tested" })).StatusCode);
        Assert.Equal("InUse", await AssetStatus(mgr3, held));
    }

    [Fact]
    public async Task A_schedule_raises_one_preventive_order_per_due_date_and_moves_on()
    {
        var (mgr, asset) = await NewAsset(); var (_, tu) = await As("technician");
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/maintenance-schedules", new { assetId = asset, title = "Quarterly service", everyDays = 0, firstDueDate = D(Today.AddDays(5)) })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/maintenance-schedules", new { assetId = asset, title = "Quarterly service", everyDays = 90 })).StatusCode);             // no first date
        Assert.Equal((HttpStatusCode)422, (await mgr.Post("/api/maintenance-schedules", new { assetId = asset, title = "Quarterly service", everyDays = 90, firstDueDate = D(Today.AddDays(-30)) })).StatusCode);
        var far = await Created(await mgr.Post("/api/maintenance-schedules", new { assetId = asset, title = "Not yet due", everyDays = 90, leadDays = 5, firstDueDate = D(Today.AddDays(60)) }));
        var sid = await Created(await mgr.Post("/api/maintenance-schedules", new { assetId = asset, title = "Quarterly service", everyDays = 90, leadDays = 7, firstDueDate = D(Today.AddDays(4)), priority = "Low", assignedTo = tu.Id, checklist = new[] { "Grease bearings", "Check oil" } }));

        Assert.Equal(1, (await (await mgr.Post("/api/maintenance-schedules/generate", new { })).Body()).GetProperty("created").GetInt32());
        var made = (await Get(mgr, $"/api/work-orders?assetId={asset}&view=all")).GetProperty("data");
        Assert.Single(made.EnumerateArray());
        var wo = made[0]; Assert.Equal("Preventive", wo.GetProperty("kind").GetString()); Assert.Equal(D(Today.AddDays(4)), wo.GetProperty("dueDate").GetString()); Assert.Equal("Low", wo.GetProperty("priority").GetString());
        var detail = await Get(mgr, $"/api/work-orders/{wo.GetProperty("id").GetGuid()}");
        Assert.Equal(2, detail.GetProperty("checklist").GetArrayLength()); Assert.Equal(sid, detail.GetProperty("scheduleId").GetGuid()); Assert.Equal("Assigned", detail.GetProperty("status").GetString());

        // the schedule moved on; running again (even in parallel) creates nothing more
        var s = (await Get(mgr, $"/api/maintenance-schedules?assetId={asset}")).EnumerateArray().First(x => x.GetProperty("id").GetGuid() == sid);
        Assert.Equal(D(Today.AddDays(94)), s.GetProperty("nextDueDate").GetString());
        var runs = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => mgr.Post("/api/maintenance-schedules/generate", new { })));
        Assert.All(runs, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single((await Get(mgr, $"/api/work-orders?assetId={asset}&view=all")).GetProperty("data").EnumerateArray());
        Assert.NotEqual(far, sid);

        // switching a schedule off stops it; the version guards edits
        var v = s.GetProperty("version").GetInt32();
        var off = await mgr.SendAsync(HttpMethod.Put, $"/api/maintenance-schedules/{sid}", new { title = "Quarterly service", everyDays = 90, leadDays = 7, active = false, version = v });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await mgr.SendAsync(HttpMethod.Put, $"/api/maintenance-schedules/{sid}", new { title = "Stale edit", everyDays = 90, version = v })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await As("asset_custodian")).b.Post("/api/maintenance-schedules/generate", new { })).StatusCode);
    }

    [Fact]
    public async Task The_summary_reports_open_overdue_and_response_numbers_and_hides_money()
    {
        var (mgr, asset) = await NewAsset(); var (tech, tu) = await As("technician");
        var late = await Created(await mgr.Post("/api/work-orders", new { assetId = asset, title = "Overdue job", dueDate = D(Today.AddDays(-2)) }));
        var done = await Created(await mgr.Post("/api/work-orders", new { assetId = asset, title = "Quick job", assignedTo = tu.Id }));
        await tech.Post($"/api/work-orders/{done}/start", new { }); await tech.Post($"/api/work-orders/{done}/costs", new { kind = "Parts", description = "Gasket", amount = 75_000m });
        await tech.Post($"/api/work-orders/{done}/complete", new { resolution = "Gasket replaced" });
        var s = await Get(mgr, "/api/work-orders/summary");
        Assert.True(s.GetProperty("open").GetInt32() >= 1); Assert.True(s.GetProperty("overdue").GetInt32() >= 1); Assert.True(s.GetProperty("completedLast30Days").GetInt32() >= 1);
        Assert.NotEqual(JsonValueKind.Null, s.GetProperty("mttrHours").ValueKind); Assert.True(s.TryGetProperty("costLast90Days", out _));
        Assert.False((await Get(tech, "/api/work-orders/summary")).TryGetProperty("costLast90Days", out _));
        var mine = (await Get(tech, "/api/work-orders?mine=true&view=all")).GetProperty("data");
        Assert.All(mine.EnumerateArray(), w => Assert.Equal(tu.Id, w.GetProperty("assignedTo").GetGuid()));
        Assert.Equal((HttpStatusCode)422, (await mgr.Get("/api/work-orders?view=bogus")).StatusCode);
        Assert.Contains((await Get(mgr, "/api/work-orders?view=active&pageSize=100")).GetProperty("data").EnumerateArray(), w => w.GetProperty("id").GetGuid() == late && w.GetProperty("overdue").GetBoolean());
    }

    [Fact]
    public async Task Another_organisation_cannot_see_or_touch_work()
    {
        var (mgr, asset) = await NewAsset(); var id = await Created(await mgr.Post("/api/work-orders", new { assetId = asset, title = "Private job" }));
        var other = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = other, Slug = "mn" + other.ToString("N")[..8], Name = "Other", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, other, fx.Clock.UtcNow); return 0; });
        var email = $"mn{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
            var hasher = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>(scope.ServiceProvider);
            var now = fx.Clock.UtcNow; var role = await db.Roles.IgnoreQueryFilters().FirstAsync(r => r.TenantId == other && r.Key == "asset_manager");
            var u = new User { TenantId = other, Email = email, Name = "Other Manager", Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = role.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var theirs = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await theirs.LoginAsync(email, Seed.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Get($"/api/work-orders/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await theirs.Post($"/api/work-orders/{id}/close", new { })).StatusCode);
        Assert.Equal(0, (await Get(theirs, "/api/work-orders?view=all")).GetProperty("total").GetInt32());
        Assert.Equal((HttpStatusCode)422, (await theirs.Post("/api/work-orders", new { assetId = asset, title = "Cross-tenant job" })).StatusCode);
        // their own numbering starts at 1
        var cat = await Created(await theirs.Post("/api/asset-categories", new { name = "Theirs", codePrefix = "TH" + Prefix()[1..3] }));
        var theirAsset = await Created(await theirs.Post("/api/assets", new { name = "Their pump", categoryId = cat }));
        var theirWo = await (await theirs.Post("/api/work-orders", new { assetId = theirAsset, title = "Their first job" })).Body();
        Assert.EndsWith("-000001", theirWo.GetProperty("number").GetString());
    }
}
