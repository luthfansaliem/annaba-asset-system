using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using AnnabaAsset.Infrastructure.Email;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Application.Auth;
using AnnabaAsset.Application.Common;
using AnnabaAsset.Application.Mfa;
using AnnabaAsset.Application.Monitoring;
using AnnabaAsset.Application.Profile;
using AnnabaAsset.Application.Settings;
using AnnabaAsset.Application.Roles;
using AnnabaAsset.Application.Users;
using AnnabaAsset.Infrastructure.Persistence;
using AnnabaAsset.Infrastructure.Security;

namespace AnnabaAsset.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddAnnabaAssetInfrastructure(this IServiceCollection services, IConfiguration config, string? connectionStringOverride = null)
    {
        services.Configure<SecurityOptions>(config.GetSection("Security"));
        // Resolve the connection string lazily so configuration added after startup (tests, host overrides) is honoured.
        services.AddDbContextFactory<AnnabaAssetDbContext>((sp, o) =>
        {
            var cs = connectionStringOverride ?? sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                     ?? throw new InvalidOperationException("ConnectionStrings:Default is required.");
            o.UseNpgsql(cs).UseSnakeCaseNamingConvention().AddInterceptors(new CommandCounter());
        });
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped(sp =>
        {
            var db = sp.GetRequiredService<IDbContextFactory<AnnabaAssetDbContext>>().CreateDbContext();
            db.Tenant = sp.GetRequiredService<ITenantContext>();
            var cache = sp.GetRequiredService<AppCache>(); db.ReferenceDataChanged = cache.Clear; // settings or organisations changed: forget what was cached
            return db;
        });
        services.AddScoped<IAppDb>(sp => sp.GetRequiredService<AnnabaAssetDbContext>());
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<ISecretProtector, AesGcmSecretProtector>();
        services.AddSingleton<IRateLimiter, PostgresRateLimiter>();
        services.AddSingleton(sp => new AppCache(TimeSpan.FromSeconds(sp.GetRequiredService<IConfiguration>().GetValue<int?>("Cache:Seconds") ?? 30))); // 0 switches the short-lived caches off
        services.AddScoped<TenantDirectory>();
        services.AddScoped<SettingsProvider>();
        services.AddScoped<AuditWriter>();
        services.AddScoped<SessionService>();
        services.AddScoped<AuthorizationService>();
        services.AddScoped<MfaService>();
        services.AddScoped<AuthService>();
        services.AddScoped<PasswordPolicy>();
        services.AddScoped<AccountService>();
        services.AddScoped<InvitationAdminService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<UserImportService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<AccountClosureService>();
        services.AddScoped<AnnabaAsset.Application.Profile.AccountExportService>();
        services.AddScoped<AccessRequestService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetNotifier>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetMasterService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetImportService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetCustodyService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetRequestService>();
        services.AddScoped<AnnabaAsset.Application.Assets.StocktakeService>();
        services.AddScoped<AnnabaAsset.Application.Assets.MaintenanceService>();
        services.AddScoped<AnnabaAsset.Application.Assets.FinanceService>();
        services.AddScoped<AnnabaAsset.Application.Assets.ReportService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AttachmentService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetIdentifierService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetMeterService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetRenewalService>();
        services.AddScoped<AnnabaAsset.Application.Assets.StockService>();
        services.AddScoped<AnnabaAsset.Application.Assets.FuelService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AssetCatalogService>();
        services.AddScoped<AnnabaAsset.Application.Assets.AnalyticsService>();
        services.Configure<AnnabaAsset.Application.Assets.IntegrationOptions>(config.GetSection("Integrations"));
        services.AddScoped<AnnabaAsset.Application.Assets.IntegrationService>();
        services.AddSingleton<AnnabaAsset.Infrastructure.Email.WebhookDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<AnnabaAsset.Infrastructure.Email.WebhookDispatcher>());
        services.AddHostedService<MaintenanceScheduler>();
        services.AddScoped<AccessReviewService>();
        services.AddScoped<TenantService>();
        services.AddScoped<RoleAdminService>();
        services.AddScoped<SessionsService>();
        services.AddScoped<MonitoringService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<AnnabaAsset.Application.Email.EmailDeliveryService>();
        services.Configure<RetentionOptions>(config.GetSection("Retention"));
        services.AddHostedService<RetentionWorker>();
        services.Configure<ReviewSchedulerOptions>(config.GetSection("ReviewScheduler"));
        services.AddHostedService<AccessReviewScheduler>();
        services.AddHostedService<AccountClosureWorker>();
        services.AddSingleton<IEmailInfo, EmailInfo>();
        services.AddScoped<IEmailCredentials, DbEmailCredentials>();
        services.AddScoped<InvitationAcceptService>();

        services.Configure<EmailOptions>(config.GetSection("Email"));
        services.AddSingleton<OutboxEmailQueue>();
        services.AddScoped<IEmailQueue, TenantEmailQueue>();
        services.AddHostedService<EmailDispatcherService>();
        services.AddHttpClient<ResendEmailSender>();
        services.AddScoped<ConsoleEmailSender>();
        services.AddScoped<SmtpEmailSender>();
        services.AddScoped<IEmailSender>(sp => sp.GetRequiredService<IOptions<EmailOptions>>().Value.Provider.Trim().ToLowerInvariant() switch
        {
            "resend" => sp.GetRequiredService<ResendEmailSender>(),
            "smtp" => sp.GetRequiredService<SmtpEmailSender>(),
            _ => sp.GetRequiredService<ConsoleEmailSender>(),
        });
        services.AddHttpClient<IBreachedPasswordChecker, HibpBreachedPasswordChecker>();
        services.Configure<SsoOptions>(config.GetSection("Sso"));
        services.AddHttpClient<IOidcClient, OidcClient>(c => c.Timeout = TimeSpan.FromSeconds(15));
        return services;
    }
}
