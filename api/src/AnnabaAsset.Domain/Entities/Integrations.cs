namespace AnnabaAsset.Domain.Entities;

/// <summary>
/// A read-only key for another system to pull asset data (the integration API). The key itself is shown once when it is made; only a keyed hash and
/// the first characters (the prefix, to recognise it in a list) are stored.
/// </summary>
public class ApiKey : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    /// <summary>"aak_" plus 8 characters; looked up first, then the secret part is compared in constant time.</summary>
    public string Prefix { get; set; } = "";
    public string KeyHash { get; set; } = "";
    /// <summary>Space-separated scopes, e.g. "assets:read costs:read".</summary>
    public string Scopes { get; set; } = "";
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public string? LastUsedIp { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
}

/// <summary>Where to send events (PRD integration). The signing secret is encrypted at rest and shown once.</summary>
public class WebhookEndpoint : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public byte[] SecretCipher { get; set; } = [];
    public byte[] SecretNonce { get; set; } = [];
    public int SecretKeyVersion { get; set; }
    /// <summary>Space-separated event names, or "*" for all.</summary>
    public string Events { get; set; } = "*";
    public bool Active { get; set; } = true;
    public int ConsecutiveFailures { get; set; }
    public string? DisabledReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public int Version { get; set; } = 1;
}

/// <summary>
/// One event for one endpoint, written in the same transaction as the change it describes (so an event is never lost and never sent for something that rolled back).
/// The payload never carries costs. It is cleared once delivered.
/// </summary>
public class WebhookDelivery : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid EndpointId { get; set; }
    public string EventType { get; set; } = "";
    public string PayloadJson { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public DateTimeOffset? FailedAt { get; set; }
    public int? LastStatus { get; set; }
    /// <summary>A short reason such as "timeout" or "blocked_address"; the receiver's response body is never stored.</summary>
    public string? LastError { get; set; }
}

public static class IntegrationCatalog
{
    public const string ScopeAssets = "assets:read";
    public const string ScopeCosts = "costs:read";
    public const string ScopeFinance = "finance:read";
    public static readonly string[] Scopes = [ScopeAssets, ScopeCosts, ScopeFinance];

    /// <summary>Everything that can be subscribed to. Asset events are the names on the asset's timeline, prefixed with <c>asset.</c>.</summary>
    public static readonly string[] Events =
    [
        "asset.created", "asset.updated", "asset.archived", "asset.restored", "asset.checked_out", "asset.checked_in", "asset.transferred", "asset.status_changed",
        "asset.disposed", "asset.work_order", "asset.location_corrected", "asset.depreciation_adjusted", "asset.receipt_confirmed", "ping",
    ];
}
