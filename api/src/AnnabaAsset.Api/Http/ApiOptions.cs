namespace AnnabaAsset.Api.Http;

public sealed class ApiOptions
{
    /// <summary>The browser-visible origin (scheme://host[:port]) that is allowed to make state-changing requests.</summary>
    public string Origin { get; set; } = "http://localhost:3000";
    /// <summary>Shared secret added by the UI proxy. When set, requests without it get 404 (API cannot be reached directly).</summary>
    public string? ProxyKey { get; set; }
    public bool AutoMigrate { get; set; }
    public bool SeedDevUsers { get; set; }
    /// <summary>Optional: when the database has no users, e-mail a super-admin invitation to this address (see Bootstrap).</summary>
    public string? BootstrapAdminEmail { get; set; }
    public string DevPassword { get; set; } = "Passw0rd!demo";
    /// <summary>Language (en or id) for sign-in screens and for people who have not chosen one. Default: Indonesian.</summary>
    public string DefaultLanguage { get; set; } = "id";
    /// <summary>
    /// How many reverse proxies in front of the UI append to X-Forwarded-For. The client IP is the entry this many places from the right:
    /// 1 = one edge proxy such as Coolify's Traefik (default); 2 = a CDN such as Cloudflare in front of it. Entries further left are written by the client and never trusted.
    /// </summary>
    public int ForwardedForHops { get; set; } = 1;

    public bool SecureCookies => Origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    /// <summary>`__Host-` prefix requires Secure + Path=/ + no Domain; used whenever the origin is HTTPS.</summary>
    public string CookieName => SecureCookies ? "__Host-sid" : "sid";
}
