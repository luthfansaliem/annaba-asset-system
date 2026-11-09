using System.Security.Claims;
using AnnabaAsset.Api.Http;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Assets;
using AnnabaAsset.Domain;
using AnnabaAsset.Domain.Entities;
using AnnabaAsset.Domain.Security;

namespace AnnabaAsset.Api.Endpoints;

public static class IntegrationEndpoints
{
    public const string PathBase = "/api/integration/v1";
    public const string ItemKey = "annabaasset.apikey";

    public static IEndpointRouteBuilder MapIntegrations(this IEndpointRouteBuilder app)
    {
        // ── managed by people with the integrations permission (normal signed-in session) ──
        var keys = app.MapGroup("/api/api-keys");
        keys.MapGet("/", async (IntegrationService svc, HttpContext ctx) => Results.Ok(await svc.KeysAsync(ctx.RequestAborted))).RequirePermission(Permissions.IntegrationsManage);
        keys.MapGet("/catalog", () => Results.Ok(new { scopes = IntegrationCatalog.Scopes, events = IntegrationCatalog.Events })).RequirePermission(Permissions.IntegrationsManage);
        keys.MapPost("/", async (NewApiKey body, IntegrationService svc, HttpContext ctx) => Results.Created("/api/api-keys", await svc.CreateKeyAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.IntegrationsManage);
        keys.MapPost("/{id:guid}/revoke", async (Guid id, IntegrationService svc, HttpContext ctx) => { await svc.RevokeKeyAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.IntegrationsManage);

        var hooks = app.MapGroup("/api/webhooks");
        hooks.MapGet("/", async (IntegrationService svc, HttpContext ctx) => Results.Ok(await svc.WebhooksAsync(ctx.RequestAborted))).RequirePermission(Permissions.IntegrationsManage);
        hooks.MapPost("/", async (SaveWebhook body, IntegrationService svc, HttpContext ctx) => Results.Created("/api/webhooks", await svc.CreateWebhookAsync(body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.IntegrationsManage);
        hooks.MapPut("/{id:guid}", async (Guid id, SaveWebhook body, IntegrationService svc, HttpContext ctx) => Results.Ok(await svc.UpdateWebhookAsync(id, body, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.IntegrationsManage);
        hooks.MapDelete("/{id:guid}", async (Guid id, IntegrationService svc, HttpContext ctx) => { await svc.DeleteWebhookAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.NoContent(); }).RequirePermission(Permissions.IntegrationsManage);
        hooks.MapPost("/{id:guid}/rotate-secret", async (Guid id, IntegrationService svc, HttpContext ctx) => Results.Ok(await svc.RotateSecretAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted))).RequirePermission(Permissions.IntegrationsManage);
        hooks.MapPost("/{id:guid}/test", async (Guid id, IntegrationService svc, HttpContext ctx) => { await svc.SendTestAsync(id, ctx.RequirePrincipal(), ctx.Client(), ctx.RequestAborted); return Results.Accepted(); }).RequirePermission(Permissions.IntegrationsManage);
        hooks.MapGet("/{id:guid}/deliveries", async (Guid id, IntegrationService svc, HttpContext ctx) => Results.Ok(await svc.DeliveriesAsync(id, ctx.RequestAborted))).RequirePermission(Permissions.IntegrationsManage);

        // ── the read-only API for other systems: a bearer key, GET only, scoped, rate limited ──
        var v1 = app.MapGroup(PathBase).AllowAnonymous();
        v1.MapGet("/assets", async (string? q, string? status, Guid? categoryId, Guid? locationId, DateTimeOffset? updatedSince, bool? archived, int? page, int? pageSize, AssetService svc, HttpContext ctx) =>
        {
            Need(ctx, IntegrationCatalog.ScopeAssets);
            return Results.Ok(await svc.ListAsync(new AssetQuery(q, categoryId, status, locationId, null, archived ?? false, "created", page ?? 1, pageSize ?? 50, null, updatedSince), ctx.RequestAborted));
        });
        v1.MapGet("/assets/{id:guid}", async (Guid id, AssetService svc, HttpContext ctx) => { Need(ctx, IntegrationCatalog.ScopeAssets); return Results.Ok(await svc.GetForKeyAsync(id, Has(ctx, IntegrationCatalog.ScopeCosts), ctx.RequestAborted)); });
        v1.MapGet("/assets/by-tag/{tag}", async (string tag, AssetService svc, HttpContext ctx) => { Need(ctx, IntegrationCatalog.ScopeAssets); return Results.Ok(await svc.GetByTagForKeyAsync(tag, Has(ctx, IntegrationCatalog.ScopeCosts), ctx.RequestAborted)); });
        v1.MapGet("/assets/{id:guid}/events", async (Guid id, AssetService svc, HttpContext ctx) => { Need(ctx, IntegrationCatalog.ScopeAssets); return Results.Ok(await svc.EventsAsync(id, ctx.RequestAborted)); });
        v1.MapGet("/categories", async (AssetMasterService svc, HttpContext ctx) => { Need(ctx, IntegrationCatalog.ScopeAssets); return Results.Ok((await svc.CategoriesAsync(false, ctx.RequestAborted)).Select(c => new { c.Id, c.Name, c.ParentId, c.CodePrefix })); });
        v1.MapGet("/locations", async (AssetMasterService svc, HttpContext ctx) => { Need(ctx, IntegrationCatalog.ScopeAssets); return Results.Ok((await svc.LocationsAsync(false, ctx.RequestAborted)).Select(l => new { l.Id, l.Name, l.Code, l.ParentId })); });
        v1.MapGet("/depreciation", async (DateOnly? period, int? page, int? pageSize, FinanceService svc, HttpContext ctx) =>
        {
            Need(ctx, IntegrationCatalog.ScopeFinance); Need(ctx, IntegrationCatalog.ScopeCosts);
            return Results.Ok(await svc.EntriesAsync(period, null, page ?? 1, pageSize ?? 50, ctx.RequestAborted));
        });
        return app;
    }

    private static ApiKeyPrincipal Key(HttpContext ctx) => ctx.Items.TryGetValue(ItemKey, out var k) && k is ApiKeyPrincipal p ? p : throw DomainException.Unauthenticated("A valid API key is required.");
    private static bool Has(HttpContext ctx, string scope) => Key(ctx).Scopes.Contains(scope);
    private static void Need(HttpContext ctx, string scope) { if (!Has(ctx, scope)) throw DomainException.DeniedBecause($"This key doesn't have the {scope} scope."); }
}

/// <summary>
/// Everything under <c>/api/integration/v1</c> is for other systems and is authenticated by <c>Authorization: Bearer aak_…</c> only: a session cookie is ignored there.
/// GET only; a missing, wrong, revoked or expired key all look the same (401); each key is rate limited. Sets the organisation from the key, after the cookie handler has run.
/// </summary>
public sealed class ApiKeyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, IntegrationService svc, ITenantContext tenant)
    {
        if (!ctx.Request.Path.StartsWithSegments(IntegrationEndpoints.PathBase)) { await next(ctx); return; }
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)) { ctx.Response.Headers.Allow = "GET, HEAD"; await ErrorWriter.Write(ctx, 405, ErrorCodes.Denied, "The integration API is read-only."); return; }

        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
        var key = await svc.AuthenticateAsync(token, ctx.Connection.RemoteIpAddress?.ToString(), ctx.RequestAborted);
        if (key is null)
        {
            ctx.Response.Headers.WWWAuthenticate = "Bearer";
            await ErrorWriter.Write(ctx, 401, ErrorCodes.Unauthenticated, "A valid API key is required."); return;
        }
        var limit = await svc.RateLimitAsync(key.KeyId, ctx.RequestAborted);
        if (!limit.Allowed) { await ErrorWriter.Write(ctx, 429, "rate_limited", "Too many requests. Slow down and retry.", null, limit.RetryAfter); return; }
        ctx.Items.Remove(SessionDefaults.ItemKey); // a cookie session never counts here
        ctx.Items[IntegrationEndpoints.ItemKey] = key;
        tenant.Use(key.TenantId, false);
        await next(ctx);
    }
}
