using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AnnabaAsset.Application.Assets;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Infrastructure.Email;
using AnnabaAsset.Tests.Infra;
using Xunit;

namespace AnnabaAsset.Tests;

/// <summary>A tiny HTTP server on loopback that records what a webhook sends and answers with a status of the test's choosing.</summary>
public sealed class WebhookSink : IDisposable
{
    private readonly HttpListener _l = new(); private readonly CancellationTokenSource _cts = new();
    public record Hit(string Method, string Path, Dictionary<string, string> Headers, string Body);
    public List<Hit> Hits { get; } = []; public int Status { get; set; } = 200;
    public string Url { get; }
    public WebhookSink()
    {
        var port = new Random().Next(20000, 60000);
        while (true) { try { _l.Prefixes.Clear(); _l.Prefixes.Add($"http://127.0.0.1:{port}/"); _l.Start(); break; } catch (HttpListenerException) { port++; } }
        Url = $"http://127.0.0.1:{port}/hook";
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var c = await _l.GetContextAsync(); using var r = new StreamReader(c.Request.InputStream, Encoding.UTF8); var body = await r.ReadToEndAsync();
                    lock (Hits) Hits.Add(new Hit(c.Request.HttpMethod, c.Request.Url!.AbsolutePath, c.Request.Headers.AllKeys.ToDictionary(k => k!, k => c.Request.Headers[k]!, StringComparer.OrdinalIgnoreCase), body));
                    c.Response.StatusCode = Status; c.Response.Close();
                }
                catch { if (_cts.IsCancellationRequested) return; }
            }
        });
    }
    public void Dispose() { _cts.Cancel(); try { _l.Close(); } catch { } }
}

/// <summary>API keys, the read-only integration API, and signed webhooks (PRD integration).</summary>
[Collection("db")]
public sealed class IntegrationTests(PostgresFixture fx)
{
    private readonly Seed _seed = new(fx.Factory, fx.Clock);
    private static string Prefix() => "G" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    private sealed record World(Guid Tenant, TestBrowser Admin, TestBrowser Mgr, TestBrowser Plain);

    private async Task<TestBrowser> LoginIn(Guid tenant, string role)
    {
        var email = $"ig{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var r = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.TenantId == tenant && x.Key == role);
            var u = new User { TenantId = tenant, Email = email, Name = "Integrator " + role, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { RoleId = r.Id, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode); return b;
    }
    private async Task<World> NewWorld()
    {
        var tenant = Guid.NewGuid();
        await _seed.Db(async db => { db.Tenants.Add(new Tenant { Id = tenant, Slug = "ig" + tenant.ToString("N")[..8], Name = "Integration org", CreatedAt = fx.Clock.UtcNow }); return await db.SaveChangesAsync(); });
        await _seed.Db(async db => { await AnnabaAsset.Infrastructure.Persistence.Seeder.SeedSystemRolesAsync(db, tenant, fx.Clock.UtcNow); return 0; });
        var admin = await LoginIn(tenant, "super_admin"); Assert.Equal(HttpStatusCode.NoContent, (await admin.Post("/api/auth/reauth", new { password = Seed.Password })).StatusCode);   // creating keys and secrets asks for a fresh password
        return new World(tenant, admin, await LoginIn(tenant, "asset_manager"), await LoginIn(tenant, "user"));
    }
    private static async Task<Guid> Created(HttpResponseMessage res)
    {
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync()); return (await res.Body()).GetProperty("id").GetGuid();
    }
    private static async Task<(Guid cat, Guid asset)> NewAsset(World w, decimal? cost = 7_000_000m)
    {
        var cat = await Created(await w.Mgr.Post("/api/asset-categories", new { name = "Int cat " + Guid.NewGuid().ToString("N")[..4], codePrefix = Prefix() }));
        var res = await w.Mgr.Post("/api/assets", new { name = "Router " + Guid.NewGuid().ToString("N")[..4], categoryId = cat, status = "InStock", acquisitionCost = cost });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode); return (cat, (await res.Body()).GetProperty("id").GetGuid());
    }
    private async Task<(Guid id, string token)> NewKey(World w, string[] scopes, int? days = null)
    {
        var res = await w.Admin.Post("/api/api-keys", new { name = "Reporting tool", scopes, expiresInDays = days });
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var b = await res.Body(); return (b.GetProperty("key").GetProperty("id").GetGuid(), b.GetProperty("token").GetString()!);
    }
    private HttpClient Bearer(string? token)
    {
        var c = fx.Factory.CreateClient(); c.DefaultRequestHeaders.Add("X-Internal-Proxy-Key", ApiFactory.ProxyKey);
        if (token is not null) c.DefaultRequestHeaders.Authorization = new("Bearer", token); return c;
    }

    // ───────── API keys ─────────
    [Fact]
    public async Task A_key_is_shown_once_listed_without_its_secret_and_only_for_people_with_the_permission()
    {
        var w = await NewWorld();
        var stale = await LoginIn(w.Tenant, "super_admin");                                                                                          // signed in, but no recent password confirmation
        var denied = await stale.Post("/api/api-keys", new { name = "Needs reauth", scopes = new[] { "assets:read" } });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode); Assert.Contains("reauth_required", await denied.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Mgr.Post("/api/api-keys", new { name = "Sneaky", scopes = new[] { "assets:read" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Mgr.Get("/api/api-keys")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Admin.Post("/api/api-keys", new { name = "x", scopes = new[] { "assets:read" } })).StatusCode);                  // name too short
        Assert.Equal((HttpStatusCode)422, (await w.Admin.Post("/api/api-keys", new { name = "No scopes", scopes = Array.Empty<string>() })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Admin.Post("/api/api-keys", new { name = "Odd scope", scopes = new[] { "admin:all" } })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Admin.Post("/api/api-keys", new { name = "Costs only", scopes = new[] { "costs:read" } })).StatusCode);              // costs needs assets

        var (id, token) = await NewKey(w, ["assets:read"], 30);
        Assert.StartsWith("aak_", token);
        var listed = await (await w.Admin.Get("/api/api-keys")).Body();
        var raw = listed.GetRawText(); Assert.DoesNotContain(token, raw); Assert.DoesNotContain("keyHash", raw, StringComparison.OrdinalIgnoreCase);
        var row = listed.EnumerateArray().First(k => k.GetProperty("id").GetGuid() == id);
        Assert.StartsWith("aak_", row.GetProperty("prefix").GetString()); Assert.True(row.GetProperty("active").GetBoolean()); Assert.Equal("assets:read", row.GetProperty("scopes")[0].GetString());
        Assert.StartsWith(row.GetProperty("prefix").GetString()!, token);
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && e.Action == "api_key.create").ToListAsync()));
        Assert.DoesNotContain(token, string.Join(" ", await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant).Where(e => e.MetaJson != null).Select(e => e.MetaJson!).ToListAsync())));   // the key never reaches the audit trail
    }

    [Fact]
    public async Task The_integration_api_is_read_only_scoped_and_hides_costs_without_the_costs_scope()
    {
        var w = await NewWorld(); var (_, asset) = await NewAsset(w);
        var (_, plain) = await NewKey(w, ["assets:read"]); var (_, withCost) = await NewKey(w, ["assets:read", "costs:read"]);
        var tag = (await (await w.Mgr.Get($"/api/assets/{asset}")).Body()).GetProperty("tag").GetString()!;

        var list = await Bearer(plain).GetAsync("/api/integration/v1/assets?pageSize=10");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode); Assert.Equal(1, (await list.Body()).GetProperty("total").GetInt32());
        var d1 = await (await Bearer(plain).GetAsync($"/api/integration/v1/assets/{asset}")).Body();
        Assert.Equal(tag, d1.GetProperty("tag").GetString()); Assert.False(d1.TryGetProperty("acquisitionCost", out _));
        var d2 = await (await Bearer(withCost).GetAsync($"/api/integration/v1/assets/by-tag/{tag}")).Body();
        Assert.Equal(7_000_000m, d2.GetProperty("acquisitionCost").GetDecimal());
        Assert.Equal(HttpStatusCode.OK, (await Bearer(plain).GetAsync($"/api/integration/v1/assets/{asset}/events")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Bearer(plain).GetAsync("/api/integration/v1/categories")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Bearer(plain).GetAsync("/api/integration/v1/locations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Bearer(plain).GetAsync("/api/integration/v1/depreciation")).StatusCode);              // needs finance:read and costs:read

        // updatedSince lets another system pull only what changed
        Assert.Equal(0, (await (await Bearer(plain).GetAsync($"/api/integration/v1/assets?updatedSince={Uri.EscapeDataString(fx.Clock.UtcNow.AddDays(1).ToString("o"))}")).Body()).GetProperty("total").GetInt32());

        // nothing can be written through it
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete })
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Bearer(plain).SendAsync(new HttpRequestMessage(method, "/api/integration/v1/assets") { Content = JsonContent.Create(new { name = "x" }) })).StatusCode);
    }

    [Fact]
    public async Task A_wrong_missing_revoked_or_expired_key_gets_the_same_401_and_a_cookie_session_does_not_count()
    {
        var w = await NewWorld(); await NewAsset(w);
        var (id, token) = await NewKey(w, ["assets:read"]); var (_, shortLived) = await NewKey(w, ["assets:read"], 1);
        const string url = "/api/integration/v1/assets";
        Assert.Equal(HttpStatusCode.OK, (await Bearer(token).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(null).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(token + "x").GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(token[..^3]).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer("aak_nonexistent_" + new string('a', 40)).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await w.Admin.Get(url)).StatusCode);                                                        // a signed-in browser session is not a key
        var res = await Bearer("nope").GetAsync(url); Assert.Equal("Bearer", res.Headers.WwwAuthenticate.ToString());

        Assert.Equal(HttpStatusCode.OK, (await Bearer(shortLived).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.Admin.Post($"/api/api-keys/{id}/revoke")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(token).GetAsync(url)).StatusCode);
        Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && e.Action == "api_key.revoke").ToListAsync()));

        // the one-day key expires: move its expiry into the past rather than moving the clock every other test shares
        await _seed.Db(async db => await db.ApiKeys.IgnoreQueryFilters().Where(k => k.Name == "Reporting tool" && k.ExpiresAt != null && k.TenantId == w.Tenant).ExecuteUpdateAsync(u => u.SetProperty(k => k.ExpiresAt, fx.Clock.UtcNow.AddMinutes(-1))));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(shortLived).GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task A_key_only_ever_sees_its_own_organisation_and_each_key_is_rate_limited()
    {
        var a = await NewWorld(); var b = await NewWorld(); await NewAsset(a); await NewAsset(a); await NewAsset(b);
        var (_, keyA) = await NewKey(a, ["assets:read"]); var (_, keyB) = await NewKey(b, ["assets:read"]);
        Assert.Equal(2, (await (await Bearer(keyA).GetAsync("/api/integration/v1/assets")).Body()).GetProperty("total").GetInt32());
        Assert.Equal(1, (await (await Bearer(keyB).GetAsync("/api/integration/v1/assets")).Body()).GetProperty("total").GetInt32());
        var tagInA = (await (await a.Mgr.Get("/api/assets?pageSize=1")).Body()).GetProperty("data")[0].GetProperty("tag").GetString();
        Assert.Equal(HttpStatusCode.NotFound, (await Bearer(keyB).GetAsync($"/api/integration/v1/assets/by-tag/{tagInA}")).StatusCode);

        HttpStatusCode last = HttpStatusCode.OK; var calls = 0;
        while (last == HttpStatusCode.OK && calls < 200) { last = (await Bearer(keyA).GetAsync("/api/integration/v1/categories")).StatusCode; calls++; }
        Assert.Equal((HttpStatusCode)429, last); Assert.InRange(calls, 20, 80);                                                                  // the test setup allows 40 a minute
        Assert.Equal(HttpStatusCode.OK, (await Bearer(keyB).GetAsync("/api/integration/v1/categories")).StatusCode);                              // another key is not affected
    }

    // ───────── webhooks ─────────
    [Fact]
    public async Task Webhook_addresses_must_be_public_https_and_only_people_with_the_permission_may_manage_them()
    {
        Assert.NotNull(IntegrationService.ValidateUrl("http://example.com/hook", false));                  // not https
        Assert.NotNull(IntegrationService.ValidateUrl("ftp://example.com/hook", false));
        Assert.NotNull(IntegrationService.ValidateUrl("https://user:pw@example.com/hook", false));         // credentials in the address
        Assert.NotNull(IntegrationService.ValidateUrl("https://localhost/hook", false));
        foreach (var ip in new[] { "127.0.0.1", "10.1.2.3", "172.16.0.9", "172.31.255.1", "192.168.1.1", "169.254.169.254", "100.64.0.1", "0.0.0.0", "[::1]", "[fe80::1]", "[fc00::1]", "[::ffff:10.0.0.1]" })
            Assert.NotNull(IntegrationService.ValidateUrl($"https://{ip}/hook", false));
        foreach (var fine in new[] { "https://example.com/hook", "https://hooks.example.org:8443/a?b=1", "https://8.8.8.8/x" }) Assert.Null(IntegrationService.ValidateUrl(fine, false));
        Assert.False(IntegrationService.IsPrivate(System.Net.IPAddress.Parse("8.8.8.8"))); Assert.True(IntegrationService.IsPrivate(System.Net.IPAddress.Parse("172.20.0.1")));
        Assert.False(IntegrationService.IsPrivate(System.Net.IPAddress.Parse("172.32.0.1")));

        var w = await NewWorld();
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Mgr.Post("/api/webhooks", new { name = "Nope", url = "https://example.com/h" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Admin.Post("/api/webhooks", new { name = "Bad address", url = "ftp://example.com/h" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await w.Admin.Post("/api/webhooks", new { name = "Bad event", url = "https://example.com/h", events = new[] { "asset.exploded" } })).StatusCode);
        var ok = await w.Admin.Post("/api/webhooks", new { name = "ERP sync", url = "https://example.com/h", events = new[] { "asset.created" } });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode); var body = await ok.Body();
        Assert.StartsWith("whsec_", body.GetProperty("secret").GetString());
        Assert.DoesNotContain("whsec_", (await (await w.Admin.Get("/api/webhooks")).Body()).GetRawText());                                       // the secret is never listed
        Assert.DoesNotContain(body.GetProperty("secret").GetString()!, string.Join(" ", await _seed.Db(db => db.WebhookEndpoints.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant).Select(e => Convert.ToHexString(e.SecretCipher)).ToListAsync())));
    }

    [Fact]
    public async Task Events_are_queued_with_the_change_signed_delivered_without_costs_and_filtered_by_subscription()
    {
        using var sink = new WebhookSink(); var w = await NewWorld();
        var created = await w.Admin.Post("/api/webhooks", new { name = "Everything", url = sink.Url });
        var hook = await created.Body(); var secret = hook.GetProperty("secret").GetString()!; var hookId = hook.GetProperty("webhook").GetProperty("id").GetGuid();
        using var sinkOnlyOut = new WebhookSink();
        await w.Admin.Post("/api/webhooks", new { name = "Hand-overs only", url = sinkOnlyOut.Url, events = new[] { "asset.checked_out" } });

        var (_, asset) = await NewAsset(w, 9_999_999m);                                                                                          // creating the asset is an event
        var queued = await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.TenantId == w.Tenant).ToListAsync());
        Assert.Single(queued); Assert.Equal("asset.created", queued[0].EventType);                                                               // only the first endpoint subscribes to it

        var dispatcher = fx.Factory.Services.GetRequiredService<WebhookDispatcher>();
        Assert.True(await dispatcher.DispatchBatchAsync(CancellationToken.None));
        Assert.Single(sink.Hits); Assert.Empty(sinkOnlyOut.Hits);
        var hit = sink.Hits[0]; Assert.Equal("POST", hit.Method);
        Assert.Equal("asset.created", hit.Headers["X-Annaba-Event"]); Assert.True(Guid.TryParse(hit.Headers["X-Annaba-Delivery"], out _));

        // the signature is HMAC-SHA256 over "timestamp.body" with the secret shown at creation
        var parts = hit.Headers["X-Annaba-Signature"].Split(','); var t = parts[0].Split('=')[1]; var v1 = parts[1].Split('=')[1];
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{hit.Body}"))).ToLowerInvariant();
        Assert.Equal(expected, v1); Assert.InRange(Math.Abs(fx.Clock.UtcNow.ToUnixTimeSeconds() - long.Parse(t)), 0, 60);

        var payload = JsonDocument.Parse(hit.Body).RootElement;
        Assert.Equal("asset.created", payload.GetProperty("type").GetString()); Assert.Equal(asset, payload.GetProperty("data").GetProperty("assetId").GetGuid());
        Assert.StartsWith("G", payload.GetProperty("data").GetProperty("tag").GetString());
        Assert.DoesNotContain("9999999", hit.Body); Assert.DoesNotContain("cost", hit.Body, StringComparison.OrdinalIgnoreCase);                  // no costs in events

        // delivered rows are kept for the history but their payload is cleared
        var row = (await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.TenantId == w.Tenant).ToListAsync()))[0];
        Assert.NotNull(row.DeliveredAt); Assert.Equal(200, row.LastStatus); Assert.Equal("", row.PayloadJson);
        var history = await (await w.Admin.Get($"/api/webhooks/{hookId}/deliveries")).Body();
        Assert.Equal("Delivered", history[0].GetProperty("status").GetString());

        Assert.Empty(sinkOnlyOut.Hits);                                                                                                         // a hand-over-only endpoint never saw the creation
    }

    [Fact]
    public async Task Failures_are_retried_then_given_up_on_and_an_endpoint_that_keeps_failing_is_switched_off()
    {
        using var sink = new WebhookSink { Status = 500 }; var w = await NewWorld();
        var hook = await (await w.Admin.Post("/api/webhooks", new { name = "Flaky", url = sink.Url })).Body(); var hookId = hook.GetProperty("webhook").GetProperty("id").GetGuid();
        await NewAsset(w);
        var dispatcher = fx.Factory.Services.GetRequiredService<WebhookDispatcher>();
        Assert.True(await dispatcher.DispatchBatchAsync(CancellationToken.None));
        var row = (await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.TenantId == w.Tenant).ToListAsync()))[0];
        Assert.Null(row.DeliveredAt); Assert.Null(row.FailedAt); Assert.Equal(1, row.Attempts); Assert.Equal("http_500", row.LastError); Assert.True(row.NextAttemptAt > fx.Clock.UtcNow);   // waits before the next try
        Assert.NotEqual("", row.PayloadJson);

        // on the last allowed attempt it is given up on; nine earlier failures plus this one switch the endpoint off
        await _seed.Db(async db =>
        {
            await db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.Id == row.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Attempts, 7).SetProperty(d => d.NextAttemptAt, fx.Clock.UtcNow.AddMinutes(-1)));
            await db.WebhookEndpoints.IgnoreQueryFilters().Where(e => e.Id == hookId).ExecuteUpdateAsync(u => u.SetProperty(e => e.ConsecutiveFailures, 9)); return 0;
        });
        Assert.True(await dispatcher.DispatchBatchAsync(CancellationToken.None));
        var after = await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().SingleAsync(d => d.Id == row.Id));
        Assert.NotNull(after.FailedAt); Assert.Equal("", after.PayloadJson);
        var ep = await _seed.Db(db => db.WebhookEndpoints.IgnoreQueryFilters().SingleAsync(e => e.Id == hookId));
        Assert.False(ep.Active); Assert.Contains("repeated failures", ep.DisabledReason);

        // a switched-off endpoint gets nothing new; switching it back on resets the count
        var hitsBefore = sink.Hits.Count; await NewAsset(w); Assert.False(await dispatcher.DispatchBatchAsync(CancellationToken.None)); Assert.Equal(hitsBefore, sink.Hits.Count);
        sink.Status = 200;
        var put = await w.Admin.SendAsync(HttpMethod.Put, $"/api/webhooks/{hookId}", new { name = "Flaky", url = sink.Url, active = true, version = ep.Version });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode); Assert.True((await put.Body()).GetProperty("active").GetBoolean());
        await NewAsset(w); Assert.True(await dispatcher.DispatchBatchAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_test_event_rotating_the_secret_and_deleting_an_endpoint_work()
    {
        using var sink = new WebhookSink(); var w = await NewWorld();
        var hook = await (await w.Admin.Post("/api/webhooks", new { name = "Check me", url = sink.Url })).Body();
        var id = hook.GetProperty("webhook").GetProperty("id").GetGuid(); var first = hook.GetProperty("secret").GetString()!;
        var dispatcher = fx.Factory.Services.GetRequiredService<WebhookDispatcher>();

        Assert.Equal(HttpStatusCode.Accepted, (await w.Admin.Post($"/api/webhooks/{id}/test")).StatusCode);
        Assert.True(await dispatcher.DispatchBatchAsync(CancellationToken.None));
        Assert.Equal("ping", sink.Hits[^1].Headers["X-Annaba-Event"]);

        var rotated = (await (await w.Admin.Post($"/api/webhooks/{id}/rotate-secret")).Body()).GetProperty("secret").GetString()!;
        Assert.NotEqual(first, rotated);
        await w.Admin.Post($"/api/webhooks/{id}/test"); Assert.True(await dispatcher.DispatchBatchAsync(CancellationToken.None));
        var hit = sink.Hits[^1]; var parts = hit.Headers["X-Annaba-Signature"].Split(','); var t = parts[0].Split('=')[1];
        string Sign(string s) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetBytes($"{t}.{hit.Body}"))).ToLowerInvariant();
        Assert.Equal(Sign(rotated), parts[1].Split('=')[1]); Assert.NotEqual(Sign(first), parts[1].Split('=')[1]);                                  // signed with the new secret from now on

        Assert.Equal(HttpStatusCode.NoContent, (await w.Admin.SendAsync(HttpMethod.Delete, $"/api/webhooks/{id}")).StatusCode);
        Assert.Empty((await (await w.Admin.Get("/api/webhooks")).Body()).EnumerateArray());
        Assert.Empty(await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.EndpointId == id).ToListAsync()));                  // its history goes with it
        foreach (var a in new[] { "webhook.create", "webhook.rotate_secret", "webhook.delete" }) Assert.NotEmpty(await _seed.Db(db => db.AuditEvents.IgnoreQueryFilters().Where(e => e.TenantId == w.Tenant && e.Action == a).ToListAsync()));
    }

    private async Task<TestBrowser> LoginWithPermissions(Guid tenant, params string[] permissions)
    {
        var email = $"cr{Guid.NewGuid():N}@test.local";
        await _seed.Db(async db =>
        {
            using var scope = fx.Factory.Services.CreateScope();
            var hasher = scope.ServiceProvider.GetRequiredService<AnnabaAsset.Application.Abstractions.IPasswordHasher>();
            var now = fx.Clock.UtcNow; var role = new Role { TenantId = tenant, Key = "cr_" + Guid.NewGuid().ToString("N")[..8], Name = "Custom " + Guid.NewGuid().ToString("N")[..6], CreatedAt = now, UpdatedAt = now };
            foreach (var p in permissions) role.Permissions.Add(new RolePermission { PermissionKey = p, GrantedAt = now });
            db.Roles.Add(role);
            var u = new User { TenantId = tenant, Email = email, Name = "Custom role", Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now, EmailVerifiedAt = now };
            u.Credential = new UserCredential { PasswordHash = hasher.Hash(Seed.Password), PasswordChangedAt = now }; u.Profile = new UserProfile();
            u.UserRoles.Add(new UserRole { Role = role, AssignedAt = now }); db.Users.Add(u); return await db.SaveChangesAsync();
        });
        var b = TestBrowser.Create(fx.Factory); Assert.Equal(HttpStatusCode.OK, (await b.LoginAsync(email, Seed.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await b.Post("/api/auth/reauth", new { password = Seed.Password })).StatusCode); return b;
    }

    [Fact]
    public async Task A_key_cannot_be_given_more_access_than_its_creator_has()
    {
        var w = await NewWorld();
        var limited = await LoginWithPermissions(w.Tenant, "integrations.manage", "assets.read");                    // may read assets but not costs or finance
        var greedy = await limited.Post("/api/api-keys", new { name = "Greedy key", scopes = new[] { "assets:read", "costs:read" } });
        Assert.Equal((HttpStatusCode)422, greedy.StatusCode); Assert.Contains("only give a key access you have", await greedy.Content.ReadAsStringAsync());
        Assert.Equal((HttpStatusCode)422, (await limited.Post("/api/api-keys", new { name = "Finance key", scopes = new[] { "assets:read", "costs:read", "finance:read" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await limited.Post("/api/api-keys", new { name = "Fair key", scopes = new[] { "assets:read" } })).StatusCode);
        var noRead = await LoginWithPermissions(w.Tenant, "integrations.manage");
        Assert.Equal((HttpStatusCode)422, (await noRead.Post("/api/api-keys", new { name = "No read key", scopes = new[] { "assets:read" } })).StatusCode);
    }

    [Fact]
    public async Task Pointing_a_webhook_somewhere_else_or_switching_it_back_on_needs_the_password_again()
    {
        var w = await NewWorld();
        var hook = await (await w.Admin.Post("/api/webhooks", new { name = "Guarded", url = "https://example.com/a" })).Body();
        var id = hook.GetProperty("webhook").GetProperty("id").GetGuid(); var version = hook.GetProperty("webhook").GetProperty("version").GetInt32();
        var stale = await LoginIn(w.Tenant, "super_admin");                                                          // signed in, no recent password confirmation
        var moved = await stale.SendAsync(HttpMethod.Put, $"/api/webhooks/{id}", new { name = "Guarded", url = "https://attacker.example.net/steal", version });
        Assert.Equal(HttpStatusCode.Forbidden, moved.StatusCode); Assert.Contains("reauth_required", await moved.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await stale.SendAsync(HttpMethod.Put, $"/api/webhooks/{id}", new { name = "Renamed only", url = "https://example.com/a", version })).StatusCode);   // other edits are fine
        Assert.Equal("https://example.com/a", (await (await w.Admin.Get("/api/webhooks")).Body())[0].GetProperty("url").GetString());
        Assert.Equal(HttpStatusCode.OK, (await w.Admin.SendAsync(HttpMethod.Put, $"/api/webhooks/{id}", new { name = "Renamed only", url = "https://example.com/b", version = version + 1 })).StatusCode);
    }

    [Fact]
    public async Task Events_wait_for_a_paused_endpoint_and_are_sent_when_it_is_switched_back_on()
    {
        using var sink = new WebhookSink(); var w = await NewWorld();
        var hook = await (await w.Admin.Post("/api/webhooks", new { name = "Pausable", url = sink.Url })).Body(); var id = hook.GetProperty("webhook").GetProperty("id").GetGuid();
        await NewAsset(w);
        var v = (await (await w.Admin.Get("/api/webhooks")).Body())[0].GetProperty("version").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await w.Admin.SendAsync(HttpMethod.Put, $"/api/webhooks/{id}", new { name = "Pausable", url = sink.Url, active = false, version = v })).StatusCode);
        var dispatcher = fx.Factory.Services.GetRequiredService<WebhookDispatcher>();
        await dispatcher.DispatchBatchAsync(CancellationToken.None);
        Assert.Empty(sink.Hits);
        var kept = (await _seed.Db(db => db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.TenantId == w.Tenant).ToListAsync()))[0];
        Assert.Null(kept.FailedAt); Assert.Null(kept.DeliveredAt); Assert.NotEqual("", kept.PayloadJson); Assert.Equal(0, kept.Attempts);               // still waiting, nothing used up
        await _seed.Db(async db => await db.WebhookDeliveries.IgnoreQueryFilters().Where(d => d.Id == kept.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.NextAttemptAt, fx.Clock.UtcNow.AddMinutes(-1))));
        Assert.Equal(HttpStatusCode.OK, (await w.Admin.SendAsync(HttpMethod.Put, $"/api/webhooks/{id}", new { name = "Pausable", url = sink.Url, active = true, version = v + 1 })).StatusCode);
        Assert.True(await dispatcher.DispatchBatchAsync(CancellationToken.None)); Assert.Single(sink.Hits);
    }
}
