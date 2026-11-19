using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using AnnabaAsset.Api;
using AnnabaAsset.Api.Endpoints;
using AnnabaAsset.Api.Http;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Infrastructure;
using AnnabaAsset.Infrastructure.Persistence;
using AnnabaAsset.Infrastructure.Security;

// Container health probe (the runtime image has no curl): `dotnet AnnabaAsset.Api.dll --healthcheck` exits 0 when /health answers.
if (args.Contains("--healthcheck"))
{
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var port = Environment.GetEnvironmentVariable("ASPNETCORE_URLS")?.Split(':').Last().TrimEnd('/') is { Length: > 0 } p && int.TryParse(p, out _) ? p : "8080";
        return (await http.GetAsync($"http://localhost:{port}/health/ready")).IsSuccessStatusCode ? 0 : 1;   // ready = the database answers and no migration is pending
    }
    catch { return 1; }
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection("Api"));
builder.Services.AddAnnabaAssetInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<AnnabaAsset.Application.Abstractions.IAppLinks, AppLinks>();

builder.Services.AddAuthentication(SessionDefaults.Scheme).AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionDefaults.Scheme, _ => { });
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()); // deny by default
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, EnvelopeAuthorizationResultHandler>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

var app = builder.Build();
{ var lang = app.Services.GetRequiredService<IOptions<ApiOptions>>().Value.DefaultLanguage?.Trim().ToLowerInvariant(); AnnabaAsset.Domain.Entities.UserProfile.DefaultLanguage = lang is "en" or "id" ? lang : "id"; }

StartupChecks.Validate(app.Services, app.Environment);

async Task MigrateAsync()
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AnnabaAssetDbContext>();
    await db.Database.MigrateAsync();
    await Seeder.SeedReferenceDataAsync(db, DateTimeOffset.UtcNow);
    await DatabaseRoles.EnsureAppRoleAsync(db, app.Configuration["Database:AppUser"], app.Configuration["Database:AppPassword"]); // least-privilege login for the running API
    if (app.Services.GetRequiredService<IOptions<ApiOptions>>().Value.SeedDevUsers && app.Environment.IsDevelopment())
        await DevData.SeedAsync(scope.ServiceProvider);
    await Bootstrap.RunAsync(scope.ServiceProvider, app.Services.GetRequiredService<IOptions<ApiOptions>>().Value.BootstrapAdminEmail);
}

// Release step: `dotnet AnnabaAsset.Api.dll --migrate` applies the migrations, seeds reference data and exits (nothing is served). Use it when you run several API instances or want migration as its own, observable step.
if (args.Contains("--migrate")) { await MigrateAsync(); Console.WriteLine("Migrations applied."); return 0; }
// Presentation step: `DEMO_USERS_PASSWORD=… dotnet AnnabaAsset.Api.dll --seed-demo-users` adds one demo account per role (see DemoUsers) and exits.
if (args.Contains("--seed-demo-users")) { using var scope = app.Services.CreateScope(); return await DemoUsers.RunAsync(scope.ServiceProvider); }
if (app.Services.GetRequiredService<IOptions<ApiOptions>>().Value.AutoMigrate) await MigrateAsync();

// Order matters: gate → error envelope → headers → authN → session state → API key (integration paths only) → CSRF → authZ
app.UseMiddleware<ProxyGateMiddleware>();
app.UseMiddleware<ExceptionEnvelopeMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseAuthentication();
app.UseMiddleware<SessionStateMiddleware>();
app.UseMiddleware<ApiKeyMiddleware>();   // after the cookie handler: for /api/integration/v1 the key decides the organisation, not a cookie
app.UseMiddleware<CsrfMiddleware>();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();   // the process is alive
// ready = the database answers and no migration is waiting; this is what the container health check uses, so "healthy" really means "can take work"
app.MapGet("/health/ready", async (AnnabaAssetDbContext db, CancellationToken ct) =>
{
    try
    {
        if (!await db.Database.CanConnectAsync(ct)) return Results.Json(new { status = "database_unreachable" }, statusCode: 503);
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
        return pending == 0 ? Results.Ok(new { status = "ready" }) : Results.Json(new { status = "migrations_pending", pending }, statusCode: 503);
    }
    catch (Exception) { return Results.Json(new { status = "database_unreachable" }, statusCode: 503); }
}).AllowAnonymous();
app.MapAuth();
app.MapSso();
app.MapAccount();
app.MapMfa();
app.MapUsers();
app.MapAccessRequests();
app.MapAccessReviews();
app.MapTenants();
app.MapAccountClosures();
app.MapRoles();
app.MapSelfService();
app.MapAssets();
app.MapIntegrations();
foreach (var module in app.Services.GetServices<IEndpointModule>()) module.Map(app);

app.Run();
return 0;

public partial class Program;
