using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.EntityFrameworkCore;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Application.Assets;

public sealed class IntegrationOptions
{
    /// <summary>When false the background sender does not run (tests call it directly). Default on.</summary>
    public bool WebhooksEnabled { get; set; } = true;
    /// <summary>Lets webhook URLs use plain http and private addresses. For local development and tests only; the startup check refuses it outside Development/Testing.</summary>
    public bool AllowPrivateTargets { get; set; }
    public int MaxAttempts { get; set; } = 8;
    public int TimeoutSeconds { get; set; } = 10;
    public int FailuresToDisable { get; set; } = 10;
    public int ApiRequestsPerMinute { get; set; } = 300;
}

public sealed record ApiKeyRow(Guid Id, string Name, string Prefix, string[] Scopes, DateTimeOffset? ExpiresAt, DateTimeOffset CreatedAt, string? CreatedByName, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt, bool Active);
public sealed record NewApiKey(string? Name, string[]? Scopes, int? ExpiresInDays);
public sealed record CreatedApiKey(ApiKeyRow Key, string Token);
public sealed record ApiKeyPrincipal(Guid KeyId, Guid TenantId, string Name, HashSet<string> Scopes);

public sealed record WebhookRow(Guid Id, string Name, string Url, string[] Events, bool Active, int ConsecutiveFailures, string? DisabledReason, DateTimeOffset CreatedAt, int Version, int Pending, DateTimeOffset? LastDeliveredAt);
public sealed record SaveWebhook(string? Name, string? Url, string[]? Events, bool? Active, int? Version);
public sealed record CreatedWebhook(WebhookRow Webhook, string Secret);
public sealed record DeliveryRow(Guid Id, string EventType, DateTimeOffset CreatedAt, int Attempts, string Status, int? LastStatus, string? LastError, DateTimeOffset? DeliveredAt);

/// <summary>
/// API keys (read-only access for other systems) and webhooks (events sent to other systems). Keys and webhook secrets are shown once; creating or rotating one
/// asks for a recent password confirmation. Webhook addresses must be https and public: the sender re-checks the address it really connects to.
/// </summary>
public sealed class IntegrationService(IAppDb db, IClock clock, AuditWriter audit, ITokenService tokens, ISecretProtector secrets, SettingsProvider settings, AuthorizationService authz, Microsoft.Extensions.Options.IOptions<IntegrationOptions> options, IRateLimiter limiter, ITenantContext tenant)
{
    public const string KeyPrefixTag = "aak_";
    public const string SecretPrefixTag = "whsec_";
    private IntegrationOptions Opt => options.Value;

    // ───────── API keys ─────────
    public async Task<List<ApiKeyRow>> KeysAsync(CancellationToken ct = default)
    {
        var rows = await db.ApiKeys.AsNoTracking().OrderByDescending(k => k.CreatedAt).Take(200).ToListAsync(ct);
        var ids = rows.Select(r => r.CreatedBy).Where(i => i != null).Select(i => i!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return rows.Select(k => ToRow(k, k.CreatedBy is { } g && names.TryGetValue(g, out var n) ? n : null)).ToList();
    }

    private ApiKeyRow ToRow(ApiKey k, string? by) => new(k.Id, k.Name, k.Prefix, k.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries), k.ExpiresAt, k.CreatedAt, by, k.LastUsedAt, k.RevokedAt, k.RevokedAt is null && (k.ExpiresAt is null || k.ExpiresAt > clock.UtcNow));

    public async Task<CreatedApiKey> CreateKeyAsync(NewApiKey req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        Guards.RequireRecentReauthForCritical(actor, await settings.GetAsync(ct), clock);
        var f = new Dictionary<string, string>();
        var name = (req.Name ?? "").Trim();
        if (name.Length is < 3 or > 120) f["name"] = "Use 3–120 characters.";
        var scopes = (req.Scopes ?? []).Select(s => s.Trim().ToLowerInvariant()).Where(s => s.Length > 0).Distinct().ToList();
        if (scopes.Count == 0 || scopes.Any(s => !IntegrationCatalog.Scopes.Contains(s))) f["scopes"] = "Choose at least one of: " + string.Join(", ", IntegrationCatalog.Scopes) + ".";
        if (scopes.Contains(IntegrationCatalog.ScopeCosts) && !scopes.Contains(IntegrationCatalog.ScopeAssets)) f["scopes"] = "The costs scope needs the assets scope too.";
        // you may only hand out what you hold: a key can't read more than its creator can
        var mine = (await authz.GetEffectivePermissionsAsync(actor.UserId, ct)).ToHashSet();
        var needs = new Dictionary<string, string> { [IntegrationCatalog.ScopeAssets] = Permissions.AssetsRead, [IntegrationCatalog.ScopeCosts] = Permissions.AssetsViewCost, [IntegrationCatalog.ScopeFinance] = Permissions.FinanceRead };
        if (scopes.Any(s => needs.TryGetValue(s, out var p) && !mine.Contains(p))) f["scopes"] = "You can only give a key access you have yourself.";
        if (req.ExpiresInDays is < 1 or > 730) f["expiresInDays"] = "Use 1–730 days, or leave empty for no expiry.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        if (await db.ApiKeys.CountAsync(k => k.RevokedAt == null, ct) >= 50) throw DomainException.Invariant("There are already 50 active keys. Revoke one you no longer use first.");

        var prefix = KeyPrefixTag + RandomText(8); var secret = tokens.NewToken();
        var token = $"{prefix}_{secret}";
        var k = new ApiKey { Name = name, Prefix = prefix, KeyHash = secrets.KeyedHash("api-key", token), Scopes = string.Join(' ', scopes), ExpiresAt = req.ExpiresInDays is { } d ? clock.UtcNow.AddDays(d) : null, CreatedAt = clock.UtcNow, CreatedBy = actor.UserId };
        db.ApiKeys.Add(k);
        audit.Record("api_key.create", "api_key", k.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = name, ["prefix"] = prefix, ["scopes"] = k.Scopes });
        await db.SaveChangesAsync(ct);
        return new CreatedApiKey(ToRow(k, actor.Name), token);
    }

    public async Task RevokeKeyAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var k = await db.ApiKeys.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("API key");
        if (k.RevokedAt is not null) return;
        k.RevokedAt = clock.UtcNow; k.RevokedBy = actor.UserId;
        audit.Record("api_key.revoke", "api_key", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = k.Name, ["prefix"] = k.Prefix });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Checks a presented key. Looks it up by prefix across organisations (the organisation is not known yet), compares the keyed hash in constant time, and refuses
    /// revoked, expired and suspended-organisation keys. Returns null for anything wrong, without saying which part was.
    /// </summary>
    public async Task<ApiKeyPrincipal?> AuthenticateAsync(string? presented, string? ip, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(presented) || presented.Length > 200 || !presented.StartsWith(KeyPrefixTag, StringComparison.Ordinal)) return null;
        var cut = presented.IndexOf('_', KeyPrefixTag.Length);
        if (cut < 0) return null;
        var prefix = presented[..cut];
        var k = await db.ApiKeys.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Prefix == prefix, ct);
        var ok = k is not null && tokens.ConstantTimeEquals(k.KeyHash, secrets.KeyedHash("api-key", presented));
        if (!ok || k is null || k.RevokedAt is not null || (k.ExpiresAt is { } e && e <= clock.UtcNow)) return null;
        if (!await db.Tenants.AsNoTracking().AnyAsync(t => t.Id == k.TenantId && t.Status == TenantStatus.Active, ct)) return null;
        // remember when it was last used, at most once a minute per key, so reading is not a write per request
        if (k.LastUsedAt is null || clock.UtcNow - k.LastUsedAt > TimeSpan.FromMinutes(1))
            await db.ApiKeys.IgnoreQueryFilters().Where(x => x.Id == k.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastUsedAt, clock.UtcNow).SetProperty(x => x.LastUsedIp, ip), ct);
        return new ApiKeyPrincipal(k.Id, k.TenantId, k.Name, k.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet());
    }

    public async Task<RateLimitResult> RateLimitAsync(Guid keyId, CancellationToken ct = default) => await limiter.HitAsync($"apikey:{keyId}", Opt.ApiRequestsPerMinute, TimeSpan.FromMinutes(1), ct);

    // ───────── webhooks ─────────
    public async Task<List<WebhookRow>> WebhooksAsync(CancellationToken ct = default)
    {
        var rows = await db.WebhookEndpoints.AsNoTracking().OrderBy(w => w.Name).Take(100).ToListAsync(ct);
        var pending = await db.WebhookDeliveries.AsNoTracking().Where(d => d.DeliveredAt == null && d.FailedAt == null).GroupBy(d => d.EndpointId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var last = await db.WebhookDeliveries.AsNoTracking().Where(d => d.DeliveredAt != null).GroupBy(d => d.EndpointId).Select(g => new { g.Key, At = g.Max(d => d.DeliveredAt) }).ToDictionaryAsync(x => x.Key, x => x.At, ct);
        return rows.Select(w => ToRow(w, pending.GetValueOrDefault(w.Id), last.GetValueOrDefault(w.Id))).ToList();
    }

    private static WebhookRow ToRow(WebhookEndpoint w, int pending, DateTimeOffset? last) => new(w.Id, w.Name, w.Url, w.Events == "*" ? ["*"] : w.Events.Split(' ', StringSplitOptions.RemoveEmptyEntries), w.Active, w.ConsecutiveFailures, w.DisabledReason, w.CreatedAt, w.Version, pending, last);

    public async Task<CreatedWebhook> CreateWebhookAsync(SaveWebhook req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        Guards.RequireRecentReauthForCritical(actor, await settings.GetAsync(ct), clock);
        var w = new WebhookEndpoint { CreatedAt = clock.UtcNow, CreatedBy = actor.UserId };
        Apply(w, req);
        if (await db.WebhookEndpoints.CountAsync(ct) >= 20) throw DomainException.Invariant("There are already 20 webhooks. Remove one first.");
        var secret = SecretPrefixTag + tokens.NewToken(); SetSecret(w, secret);
        db.WebhookEndpoints.Add(w);
        audit.Record("webhook.create", "webhook", w.Id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = w.Name, ["host"] = HostOf(w.Url) });
        await db.SaveChangesAsync(ct);
        return new CreatedWebhook(ToRow(w, 0, null), secret);
    }

    public async Task<WebhookRow> UpdateWebhookAsync(Guid id, SaveWebhook req, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Webhook");
        AssetMasterService.CheckVersion(w.Version, req.Version);
        var before = w.Url; var wasActive = w.Active;
        Apply(w, req);
        // sending events somewhere else, or switching a stopped endpoint back on, asks for the password like creating one does
        if (before != w.Url || (req.Active == true && !wasActive)) Guards.RequireRecentReauthForCritical(actor, await settings.GetAsync(ct), clock);
        if (req.Active is { } on) { if (on && !w.Active) { w.ConsecutiveFailures = 0; w.DisabledReason = null; } w.Active = on; }
        w.Version++;
        audit.Record("webhook.update", "webhook", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, diff: before != w.Url ? [new AuditDiff("host", HostOf(before), HostOf(w.Url))] : null);
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { throw DomainException.Conflict("Someone else changed this just now. Reload to see the latest version."); }
        return (await WebhooksAsync(ct)).First(x => x.Id == id);
    }

    public async Task DeleteWebhookAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Webhook");
        db.WebhookEndpoints.Remove(w);
        audit.Record("webhook.delete", "webhook", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = w.Name });
        await db.SaveChangesAsync(ct);
    }

    public async Task<CreatedWebhook> RotateSecretAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        Guards.RequireRecentReauthForCritical(actor, await settings.GetAsync(ct), clock);
        var w = await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Webhook");
        var secret = SecretPrefixTag + tokens.NewToken(); SetSecret(w, secret); w.Version++;
        audit.Record("webhook.rotate_secret", "webhook", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email, new Dictionary<string, string> { ["name"] = w.Name });
        await db.SaveChangesAsync(ct);
        return new CreatedWebhook((await WebhooksAsync(ct)).First(x => x.Id == id), secret);
    }

    /// <summary>Queues a "ping" so the receiver can be checked end to end; it goes through the same sender, signature and retries as real events.</summary>
    public async Task SendTestAsync(Guid id, SessionPrincipal actor, ClientInfo client, CancellationToken ct = default)
    {
        var w = await db.WebhookEndpoints.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("Webhook");
        var did = Guid.CreateVersion7();
        var payload = System.Text.Json.JsonSerializer.Serialize(new { id = did, type = "ping", occurredAt = clock.UtcNow, data = new { message = "This is a test event from Annaba Asset." } }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        db.WebhookDeliveries.Add(new WebhookDelivery { Id = did, EndpointId = w.Id, EventType = "ping", PayloadJson = payload, CreatedAt = clock.UtcNow, NextAttemptAt = clock.UtcNow });
        audit.Record("webhook.test", "webhook", id.ToString(), Outcome.Success, client, actor.UserId, actor.Email);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<DeliveryRow>> DeliveriesAsync(Guid id, CancellationToken ct = default)
    {
        if (!await db.WebhookEndpoints.AnyAsync(x => x.Id == id, ct)) throw DomainException.NotFound("Webhook");
        var rows = await db.WebhookDeliveries.AsNoTracking().Where(d => d.EndpointId == id).OrderByDescending(d => d.CreatedAt).Take(50).ToListAsync(ct);
        return rows.Select(d => new DeliveryRow(d.Id, d.EventType, d.CreatedAt, d.Attempts, d.DeliveredAt is not null ? "Delivered" : d.FailedAt is not null ? "Failed" : d.Attempts == 0 ? "Waiting" : "Retrying", d.LastStatus, d.LastError, d.DeliveredAt)).ToList();
    }

    public byte[] SecretOf(WebhookEndpoint w) => secrets.Unprotect(new ProtectedSecret(w.SecretCipher, w.SecretNonce, w.SecretKeyVersion), w.Id.ToByteArray());

    // ───────── helpers ─────────
    private void SetSecret(WebhookEndpoint w, string secret)
    {
        var p = secrets.Protect(Encoding.UTF8.GetBytes(secret), w.Id.ToByteArray());
        w.SecretCipher = p.Ciphertext; w.SecretNonce = p.Nonce; w.SecretKeyVersion = p.KeyVersion;
    }

    private void Apply(WebhookEndpoint w, SaveWebhook req)
    {
        var f = new Dictionary<string, string>();
        var name = (req.Name ?? "").Trim();
        if (name.Length is < 3 or > 120) f["name"] = "Use 3–120 characters.";
        var urlError = ValidateUrl(req.Url, Opt.AllowPrivateTargets); if (urlError is not null) f["url"] = urlError;
        var events = (req.Events ?? ["*"]).Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0).Distinct().ToList();
        if (events.Count == 0) events = ["*"];
        if (events.Any(e => e != "*" && !IntegrationCatalog.Events.Contains(e))) f["events"] = "Unknown event. Choose from the list.";
        if (f.Count > 0) throw DomainException.Validation("Please correct the highlighted fields.", f);
        w.Name = name; w.Url = req.Url!.Trim(); w.Events = events.Contains("*") ? "*" : string.Join(' ', events);
    }

    /// <summary>The address must be absolute https without credentials, and not a literal private, loopback or link-local address. The sender checks the resolved address again when it connects.</summary>
    public static string? ValidateUrl(string? url, bool allowPrivate)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 500 || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return "Enter a full address such as https://example.com/hooks.";
        if (u.Scheme != Uri.UriSchemeHttps && !(allowPrivate && u.Scheme == Uri.UriSchemeHttp)) return "The address must start with https://.";
        if (!string.IsNullOrEmpty(u.UserInfo)) return "Leave the user name and password out of the address.";
        if (u.Host.Length == 0 || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) && !allowPrivate) return "That address is not reachable from the internet.";
        if (IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip) && IsPrivate(ip) && !allowPrivate) return "That address is private. Use a public address.";
        return null;
    }

    /// <summary>Loopback, private (RFC 1918), link-local (incl. cloud metadata 169.254.x.x), carrier-grade NAT, unique-local and multicast addresses.</summary>
    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.None)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and <= 127) || b[0] >= 224
                || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2) || (b[0] == 198 && b[1] is 18 or 19) || (b[0] == 198 && b[1] == 51 && b[2] == 100) || (b[0] == 203 && b[1] == 0 && b[2] == 113);
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            // unique-local, plus the ranges that can carry an IPv4 address inside: NAT64 (64:ff9b::/96), 6to4 (2002::/16) and Teredo (2001::/32)
            var embedded = (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B) || (b[0] == 0x20 && b[1] == 0x02) || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00);
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC || embedded;
        }
        return true;
    }

    private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
    private static string RandomText(int n)
    {
        const string alphabet = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return string.Create(n, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(alphabet.Length)]; });
    }
}
