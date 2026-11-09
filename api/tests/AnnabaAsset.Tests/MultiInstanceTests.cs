using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Infrastructure.Email;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>
/// Two API instances on one database, as in a scaled-out deployment: sessions, numbering, claims, schedules, webhook sending and rate limits must hold up when both act at once.
/// Each instance is a separate host with its own caches and background services, sharing only PostgreSQL.
/// </summary>
[Collection("db")]
public sealed class MultiInstanceTests(PostgresFixture fx) : IAsyncLifetime
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private ApiFactory _b = null!;
    public Task InitializeAsync() { _b = new ApiFactory(fx.AdminConnectionString, fx.Clock); _ = _b.Services; return Task.CompletedTask; }
    public async Task DisposeAsync() => await _b.DisposeAsync();

    private static string Prefix() => "M" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
    private sealed record World(Guid Tenant, TestBrowser MgrA, TestBrowser MgrB, TestBrowser AdminA, TestBrowser AdminB);

    private TestBrowser OnB(TestBrowser a) => new(_b, a.Ip) { CookieValue = a.CookieValue, CsrfToken = a.CsrfToken, UserAgent = a.UserAgent };   // the same signed-in session, presented to the other instance

    private async Task<TestBrowser> LoginIn(Guid tenant, string role)
    {
        var email = $"mi{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Scale " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return b;
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "mi" + tenant.ToString("N")[..8], Name = "Scaled org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var mgr = await LoginIn(tenant, "asset_manager"); var admin = await LoginIn(tenant, "super_admin");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Post("/api/auth/reauth", new { password = Seed.Password })).StatusCode);
        return new World(tenant, mgr, OnB(mgr), admin, OnB(admin));
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task A_session_works_on_either_instance_and_tags_stay_unique_when_both_register_assets_at_once()
    {
        var w = await NewWorld();
        var cat = await Created(await w.MgrA.Post("/api/asset-categories", new { name = "Scaled cat", codePrefix = Prefix() }));
        Assert.Equal(HttpStatusCode.OK, (await w.MgrB.Get("/api/assets")).StatusCode);                                  // the cookie made on A is honoured by B

        var results = await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Task.Run(async () =>
        {
            var b = i % 2 == 0 ? w.MgrA : w.MgrB;
            var res = await b.Post("/api/assets", new { name = "Parallel " + i, categoryId = cat, status = "InStock" });
            Assert.Equal(HttpStatusCode.Created, res.StatusCode); return (await res.Body()).GetProperty("tag").GetString()!;
        })));
        Assert.Equal(60, results.Distinct().Count());
        var seq = results.Select(t => int.Parse(t.Split('-')[^1])).Order().ToList();
        Assert.Equal(Enumerable.Range(seq[0], 60), seq);                                                               // numbered without gaps or repeats
    }

    [Fact]
    public async Task Only_one_of_many_simultaneous_hand_outs_wins_whichever_instance_it_hits()
    {
        var w = await NewWorld();
        var cat = await Created(await w.MgrA.Post("/api/asset-categories", new { name = "Race cat", codePrefix = Prefix() }));
        var asset = await Created(await w.MgrA.Post("/api/assets", new { name = "Contested", categoryId = cat, status = "InStock" }));
        var version = (await (await w.MgrA.Get($"/api/assets/{asset}")).Body()).GetProperty("version").GetInt32();
        // the people must belong to this organisation
        var holders = new List<Guid>();
        for (var i = 0; i < 8; i++) { var email = $"hold{i}{Guid.NewGuid():N}@test.local"; holders.Add(await MakeUser(w.Tenant, email)); }

        var codes = await Task.WhenAll(holders.Select((h, i) => Task.Run(async () =>
            (await (i % 2 == 0 ? w.MgrA : w.MgrB).Post($"/api/assets/{asset}/check-out", new { holderUserId = h, version })).StatusCode)));
        Assert.Equal(1, codes.Count(c => c == HttpStatusCode.OK)); Assert.Equal(7, codes.Count(c => c == HttpStatusCode.Conflict));
        Assert.Single(await _seed.Db(db => db.AssetAssignments.IgnoreQueryFilters().Where(a => a.AssetId == asset && a.ReturnedAt == null).ToListAsync()));
    }

    private async Task<Guid> MakeUser(Guid tenant, string email)
    {
        Guid id = default;
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == "user");
            var u = new User { TenantId = tenant, Email = email, Name = "Holder", Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); id = u.Id; return await db.SaveChangesAsync();
        });
        return id;
    }

    [Fact]
    public async Task A_due_stocktake_schedule_starts_exactly_one_count_when_both_instances_run_it_together()
    {
        var w = await NewWorld();
        var cat = await Created(await w.MgrA.Post("/api/asset-categories", new { name = "Sched cat", codePrefix = Prefix() }));
        for (var i = 0; i < 3; i++) await Created(await w.MgrA.Post("/api/assets", new { name = "Counted " + i, categoryId = cat, status = "InStock" }));
        var today = DateOnly.FromDateTime(fx.Clock.UtcNow.UtcDateTime).ToString("yyyy-MM-dd");
        await Created(await w.MgrA.Post("/api/stocktake-schedules", new { name = "Both run me", everyMonths = 1, firstDueDate = today }));

        var runs = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(async () => (await (i % 2 == 0 ? w.MgrA : w.MgrB).Post("/api/stocktake-schedules/run")).StatusCode)));
        Assert.All(runs, c => Assert.Equal(HttpStatusCode.OK, c));
        Assert.Single(await _seed.Db(db => db.Stocktakes.IgnoreQueryFilters().Where(s => s.TenantId == w.Tenant).ToListAsync()));
        Assert.Single(await _seed.Db(db => db.StocktakeSchedules.IgnoreQueryFilters().Where(s => s.TenantId == w.Tenant && s.Version == 2).ToListAsync()));   // moved on exactly once
    }

    [Fact]
    public async Task Webhooks_are_each_sent_exactly_once_when_two_senders_work_the_same_queue()
    {
        using var sink = new WebhookSink(); var w = await NewWorld();
        Assert.Equal(HttpStatusCode.Created, (await w.AdminA.Post("/api/webhooks", new { name = "Shared queue", url = sink.Url })).StatusCode);
        var cat = await Created(await w.MgrA.Post("/api/asset-categories", new { name = "Hook cat", codePrefix = Prefix() }));
        for (var i = 0; i < 12; i++) await Created(await w.MgrB.Post("/api/assets", new { name = "Hooked " + i, categoryId = cat, status = "InStock" }));
        Assert.Equal(12, (await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.TenantId == w.Tenant).ToListAsync())).Count);

        var a = fx.Factory.Services.GetRequiredService<WebhookDispatcher>(); var b = _b.Services.GetRequiredService<WebhookDispatcher>();
        async Task Drain(WebhookDispatcher d) { while (await d.DispatchBatchAsync(CancellationToken.None)) { } }
        await Task.WhenAll(Task.Run(() => Drain(a)), Task.Run(() => Drain(b)));

        var ids = sink.Hits.Select(h => h.Headers["X-Annaba-Delivery"]).ToList();
        Assert.Equal(12, ids.Count); Assert.Equal(12, ids.Distinct().Count());                                          // nothing twice, nothing missed
        Assert.All(await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.TenantId == w.Tenant).ToListAsync()), d => { Assert.NotNull(d.DeliveredAt); Assert.Equal(1, d.Attempts); });
    }

    [Fact]
    public async Task An_api_keys_rate_limit_is_shared_by_both_instances()
    {
        var w = await NewWorld();
        var created = await w.AdminA.Post("/api/api-keys", new { name = "Shared limit", scopes = new[] { "assets:read" } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode); var token = (await created.Body()).GetProperty("token").GetString()!;
        HttpClient Client(ApiFactory f) { var c = f.CreateClient(); c.DefaultRequestHeaders.Add("X-Internal-Proxy-Key", ApiFactory.ProxyKey); c.DefaultRequestHeaders.Authorization = new("Bearer", token); return c; }
        var a = Client(fx.Factory); var b = Client(_b);
        var ok = 0; HttpStatusCode last = HttpStatusCode.OK;
        for (var i = 0; i < 100 && last == HttpStatusCode.OK; i++) { last = (await (i % 2 == 0 ? a : b).GetAsync("/api/integration/v1/categories")).StatusCode; if (last == HttpStatusCode.OK) ok++; }
        Assert.Equal((HttpStatusCode)429, last); Assert.InRange(ok, 30, 45);                                            // the configured 40 a minute, counted across both
    }
}
