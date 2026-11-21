using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using AnnabaAsset.Application.Abstractions;
using AnnabaAsset.Domain.Entities;

namespace AnnabaAsset.Infrastructure.Persistence;

public class AnnabaAssetDbContext(DbContextOptions<AnnabaAssetDbContext> options) : DbContext(options), IAppDb
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserCredential> Credentials => Set<UserCredential>();
    public DbSet<UserProfile> Profiles => Set<UserProfile>();
    public DbSet<Avatar> Avatars => Set<Avatar>();
    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<MfaFactor> MfaFactors => Set<MfaFactor>();
    public DbSet<MfaRecoveryCode> MfaRecoveryCodes => Set<MfaRecoveryCode>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<InvitationRole> InvitationRoles => Set<InvitationRole>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<SecurityEvent> SecurityEvents => Set<SecurityEvent>();
    public DbSet<SystemSetting> Settings => Set<SystemSetting>();
    public DbSet<RateLimitBucket> RateLimitBuckets => Set<RateLimitBucket>();
    public DbSet<OutboxEmail> OutboxEmails => Set<OutboxEmail>();
    public DbSet<AccessRequest> AccessRequests => Set<AccessRequest>();
    public DbSet<AccessReview> AccessReviews => Set<AccessReview>();
    public DbSet<UserIdentity> UserIdentities => Set<UserIdentity>();
    public DbSet<AccessReviewItem> AccessReviewItems => Set<AccessReviewItem>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<AccessReviewSchedule> AccessReviewSchedules => Set<AccessReviewSchedule>();
    public DbSet<TenantSetting> TenantSettings => Set<TenantSetting>();
    public DbSet<AccountClosureRequest> AccountClosureRequests => Set<AccountClosureRequest>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<CostCenter> CostCenters => Set<CostCenter>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetEvent> AssetEvents => Set<AssetEvent>();
    public DbSet<AssetTagCounter> AssetTagCounters => Set<AssetTagCounter>();
    public DbSet<AssetAssignment> AssetAssignments => Set<AssetAssignment>();
    public DbSet<AssetRequest> AssetRequests => Set<AssetRequest>();
    public DbSet<Stocktake> Stocktakes => Set<Stocktake>();
    public DbSet<StocktakeItem> StocktakeItems => Set<StocktakeItem>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<WorkOrderCost> WorkOrderCosts => Set<WorkOrderCost>();
    public DbSet<MaintenanceSchedule> MaintenanceSchedules => Set<MaintenanceSchedule>();
    public DbSet<FinanceSettings> FinanceSettings => Set<FinanceSettings>();
    public DbSet<DepreciationEntry> DepreciationEntries => Set<DepreciationEntry>();
    public DbSet<DepreciationAdjustment> DepreciationAdjustments => Set<DepreciationAdjustment>();
    public DbSet<StocktakeSchedule> StocktakeSchedules => Set<StocktakeSchedule>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<WebhookEndpoint> WebhookEndpoints => Set<WebhookEndpoint>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<FiscalPeriod> FiscalPeriods => Set<FiscalPeriod>();
    public DbSet<Disposal> Disposals => Set<Disposal>();
    public DbSet<AssetAttachment> AssetAttachments => Set<AssetAttachment>();
    public DbSet<AssetIdentifier> AssetIdentifiers => Set<AssetIdentifier>();
    public DbSet<AssetMeterReading> AssetMeterReadings => Set<AssetMeterReading>();
    public DbSet<AssetRenewal> AssetRenewals => Set<AssetRenewal>();
    public DbSet<StockItem> StockItems => Set<StockItem>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<FuelEntry> FuelEntries => Set<FuelEntry>();
    public DbSet<Vendor> Vendors => Set<Vendor>();
    public DbSet<AssetModel> AssetModels => Set<AssetModel>();

    /// <summary>Set by the scoped factory registration; null for workers and design time (then nothing is filtered).</summary>
    public ITenantContext? Tenant { get; set; }
    private bool TenantScoped => Tenant?.Scoped == true;
    private Guid CurrentTenant => Tenant?.TenantId ?? Guid.Empty;

    protected override void OnConfiguring(DbContextOptionsBuilder o) => o.ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));

    private void Filter<T>(ModelBuilder b) where T : class, ITenantScoped => b.Entity<T>().HasQueryFilter(e => !TenantScoped || e.TenantId == CurrentTenant);

    /// <summary>In a tenant scope every new row belongs to that tenant, whatever the caller set. Unscoped writers (sign-in, registration) keep what they set, and audit/security rows take their person's tenant.</summary>
    private async Task StampTenantAsync(CancellationToken ct)
    {
        var added = ChangeTracker.Entries<ITenantScoped>().Where(e => e.State == EntityState.Added).ToList();
        if (added.Count == 0) return;
        if (TenantScoped) { foreach (var e in added) e.Entity.TenantId = CurrentTenant; return; }
        var loose = added.Where(e => e.Entity.TenantId == Domain.Entities.Tenant.DefaultId && e.Entity is AuditEvent or SecurityEvent).ToList();
        if (loose.Count == 0) return;
        Guid? Who(ITenantScoped t) => t is AuditEvent a ? a.ActorId : t is SecurityEvent x ? x.UserId : null;
        var ids = loose.Select(e => Who(e.Entity)).Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        if (ids.Count == 0) return;
        // People created in this same save (accepting an invitation) aren't in the database yet: take their organisation from the tracked row.
        var map = ChangeTracker.Entries<User>().Where(e => e.State == EntityState.Added && ids.Contains(e.Entity.Id)).ToDictionary(e => e.Entity.Id, e => e.Entity.TenantId);
        var rest = ids.Where(i => !map.ContainsKey(i)).ToList();
        if (rest.Count > 0) foreach (var kv in await Users.IgnoreQueryFilters().Where(u => rest.Contains(u.Id)).Select(u => new { u.Id, u.TenantId }).ToListAsync(ct)) map[kv.Id] = kv.TenantId;
        foreach (var e in loose) if (Who(e.Entity) is { } id && map.TryGetValue(id, out var tid)) e.Entity.TenantId = tid;
    }

    /// <summary>Raised after a save that changed system settings, organisation settings or organisations (clears the short-lived caches).</summary>
    public Action? ReferenceDataChanged { get; set; }
    public event Action? PermissionDataChanged;

    private (bool Reference, bool Permissions) Touched()
    {
        var reference = false; var permissions = false;
        foreach (var e in ChangeTracker.Entries())
        {
            if (e.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (e.Entity is Domain.Entities.Tenant or SystemSetting or TenantSetting) reference = true;
            else if (e.Entity is UserRole or RolePermission or Role or User) permissions = true;
        }
        return (reference, permissions);
    }

    private void Raise((bool Reference, bool Permissions) t) { if (t.Reference) ReferenceDataChanged?.Invoke(); if (t.Permissions) PermissionDataChanged?.Invoke(); }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await StampTenantAsync(cancellationToken);
        await QueueWebhooksAsync(cancellationToken);
        var touched = Touched();
        var n = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        Raise(touched); return n;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTenantAsync(CancellationToken.None).GetAwaiter().GetResult();
        var touched = Touched();
        var n = base.SaveChanges(acceptAllChangesOnSuccess);
        Raise(touched); return n;
    }

    /// <summary>
    /// Transactional outbox for webhooks: every event added to an asset's timeline in this save becomes one delivery per subscribed endpoint, written in the same transaction,
    /// so an event is never lost and never sent for a change that rolled back. Payloads carry ids, tag and status words only: no costs, no free text beyond the reason.
    /// </summary>
    private async Task QueueWebhooksAsync(CancellationToken ct)
    {
        var added = ChangeTracker.Entries<AssetEvent>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        if (added.Count == 0) return;
        var byTenant = added.GroupBy(e => e.TenantId == default ? Domain.Entities.Tenant.DefaultId : e.TenantId).ToList();
        foreach (var g in byTenant)
        {
            var endpoints = await WebhookEndpoints.IgnoreQueryFilters().AsNoTracking().Where(w => w.TenantId == g.Key && w.Active).Select(w => new { w.Id, w.Events }).ToListAsync(ct);
            if (endpoints.Count == 0) continue;
            var assetIds = g.Select(e => e.AssetId).Distinct().ToList();
            var tags = await Assets.IgnoreQueryFilters().AsNoTracking().Where(a => assetIds.Contains(a.Id)).Select(a => new { a.Id, a.Tag }).ToDictionaryAsync(a => a.Id, a => a.Tag, ct);
            // an asset created in this very save is not in the database yet
            foreach (var a in ChangeTracker.Entries<Asset>().Where(x => x.State == EntityState.Added)) tags[a.Entity.Id] = a.Entity.Tag;
            foreach (var ev in g)
            {
                var type = "asset." + ev.Type;
                if (!IntegrationCatalog.Events.Contains(type)) continue;
                var id = Guid.CreateVersion7();
                var payload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    id, type, occurredAt = ev.Ts,
                    data = new { assetId = ev.AssetId, tag = tags.GetValueOrDefault(ev.AssetId), fromStatus = ev.FromStatus, toStatus = ev.ToStatus, reason = ev.Reason },
                }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                foreach (var ep in endpoints)
                {
                    if (ep.Events != "*" && !ep.Events.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(type)) continue;
                    WebhookDeliveries.Add(new WebhookDelivery { TenantId = g.Key, EndpointId = ep.Id, EventType = type, PayloadJson = payload, CreatedAt = ev.Ts, NextAttemptAt = ev.Ts });
                }
            }
        }
    }

    public void ResetTracking() => ChangeTracker.Clear();

    public Task<int> ExecuteSqlAsync(FormattableString sql, CancellationToken ct = default) => Database.ExecuteSqlAsync(sql, ct);

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is not null) return await work();
        await using IDbContextTransaction tx = await Database.BeginTransactionAsync(ct);
        try { var r = await work(); await tx.CommitAsync(ct); return r; }
        catch { await tx.RollbackAsync(ct); throw; }
    }

    /// <summary>Asset register tables (docs/asset-management/05-design-phase1.md §2).</summary>
    private static void ConfigureAssets(ModelBuilder b)
    {
        b.Entity<AssetCategory>(e =>
        {
            e.ToTable("asset_categories"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.CodePrefix).HasMaxLength(6).IsRequired();
            e.Property(x => x.CustomFieldDefsJson).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(x => x.Version).HasDefaultValue(1);
            e.HasOne<AssetCategory>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.CodePrefix }).IsUnique().HasFilter("archived_at IS NULL");
            e.HasIndex(x => new { x.TenantId, x.ParentId, x.Name });
        });
        b.Entity<Location>(e =>
        {
            e.ToTable("locations"); e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(40).IsRequired();
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Type).HasMaxLength(40);
            e.Property(x => x.Version).HasDefaultValue(1);
            e.HasOne<Location>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.ParentId });
        });
        b.Entity<CostCenter>(e =>
        {
            e.ToTable("cost_centers"); e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(40).IsRequired();
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Version).HasDefaultValue(1);
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });
        b.Entity<Asset>(e =>
        {
            e.ToTable("assets", t =>
            {
                t.HasCheckConstraint("ck_assets_cost_nonneg", "acquisition_cost IS NULL OR acquisition_cost >= 0");
                t.HasCheckConstraint("ck_assets_name_len", "length(trim(name)) >= 2");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Tag).HasMaxLength(40).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.SerialNo).HasMaxLength(120);
            e.Property(x => x.Stage).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AcquisitionCost).HasColumnType("numeric(18,2)");
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().IsRequired().HasDefaultValue("IDR");
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.DepreciationMethod).HasConversion<string>().HasMaxLength(20).HasDefaultValue(DepreciationMethod.None);
            e.Property(x => x.FiscalGroup).HasConversion<string>().HasMaxLength(24).HasDefaultValue(FiscalGroup.None);
            e.Property(x => x.FiscalMethod).HasConversion<string>().HasMaxLength(20).HasDefaultValue(DepreciationMethod.None);
            e.Property(x => x.ResidualValue).HasColumnType("numeric(18,2)").HasDefaultValue(0m);
            e.Property(x => x.CustomFieldsJson).HasColumnType("jsonb").HasDefaultValue("{}");
            e.Property(x => x.MeterUnit).HasConversion<string>().HasMaxLength(10).HasDefaultValue(MeterUnit.None);
            e.Property(x => x.MeterValue).HasColumnType("numeric(12,1)");
            e.Property(x => x.Version).HasDefaultValue(1).IsConcurrencyToken(); // two saves from the same version can't both win
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CostCenter).WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.Tag }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.CategoryId });
            e.HasIndex(x => new { x.TenantId, x.LocationId });
            e.HasIndex(x => new { x.TenantId, x.CreatedAt });
            // the register screens only show live assets: partial indexes keep those lists, counts and sorts small
            e.HasIndex(x => new { x.TenantId, x.CreatedAt }, "ix_assets_live_created").HasFilter("archived_at IS NULL").IsDescending(false, true);
            e.HasIndex(x => new { x.TenantId, x.Name }, "ix_assets_live_name").HasFilter("archived_at IS NULL");
            e.HasIndex(x => new { x.TenantId, x.Status }, "ix_assets_live_status").HasFilter("archived_at IS NULL");
        });
        b.Entity<AssetEvent>(e =>
        {
            e.ToTable("asset_events"); e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.ActorLabel).HasMaxLength(320).IsRequired();
            e.Property(x => x.Type).HasMaxLength(60).IsRequired();
            e.Property(x => x.FromStatus).HasMaxLength(20);
            e.Property(x => x.ToStatus).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.MetaJson).HasColumnType("jsonb");
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AssetId, x.Ts });
        });
        b.Entity<ApiKey>(e =>
        {
            e.ToTable("api_keys"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120); e.Property(x => x.Prefix).HasMaxLength(16); e.Property(x => x.KeyHash).HasMaxLength(128); e.Property(x => x.Scopes).HasMaxLength(200); e.Property(x => x.LastUsedIp).HasMaxLength(64);
            e.HasIndex(x => x.Prefix).IsUnique();   // global on purpose: the organisation is not known until the key has been looked up
        });
        b.Entity<WebhookEndpoint>(e =>
        {
            e.ToTable("webhook_endpoints"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120); e.Property(x => x.Url).HasMaxLength(500); e.Property(x => x.Events).HasMaxLength(1000); e.Property(x => x.DisabledReason).HasMaxLength(200);
            e.Property(x => x.Version).IsConcurrencyToken();
        });
        b.Entity<WebhookDelivery>(e =>
        {
            e.ToTable("webhook_deliveries"); e.HasKey(x => x.Id);
            e.Property(x => x.EventType).HasMaxLength(60); e.Property(x => x.LastError).HasMaxLength(60);
            e.HasOne<WebhookEndpoint>().WithMany().HasForeignKey(x => x.EndpointId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.DeliveredAt, x.FailedAt, x.NextAttemptAt });
            e.HasIndex(x => new { x.EndpointId, x.CreatedAt });
        });
        b.Entity<StocktakeSchedule>(e =>
        {
            e.ToTable("stocktake_schedules"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AssetCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.Active, x.NextDueDate });
        });
        b.Entity<DepreciationAdjustment>(e =>
        {
            e.ToTable("depreciation_adjustments"); e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AssetId, x.Period });
            e.HasIndex(x => x.Period);
        });
        b.Entity<AssetAssignment>(e =>
        {
            e.ToTable("asset_assignments"); e.HasKey(x => x.Id);
            e.Property(x => x.ConditionOut).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.ConditionIn).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.NoteOut).HasMaxLength(500);
            e.Property(x => x.NoteIn).HasMaxLength(500);
            e.Property(x => x.ReceiptNo).HasMaxLength(30);
            e.HasIndex(x => new { x.TenantId, x.ReceiptNo }).IsUnique().HasFilter("receipt_no IS NOT NULL");
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Holder).WithMany().HasForeignKey(x => x.HolderUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.AssetId).IsUnique().HasFilter("returned_at IS NULL"); // one holder at a time, enforced by the database
            e.HasIndex(x => new { x.HolderUserId, x.ReturnedAt });
            e.HasIndex(x => new { x.AssetId, x.AssignedAt });
        });
        b.Entity<AssetRequest>(e =>
        {
            e.ToTable("asset_requests"); e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.HasOne(x => x.Requester).WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt });
            e.HasIndex(x => x.RequesterId);
            e.HasIndex(x => new { x.AssetId, x.Kind }).IsUnique().HasFilter("status = 'Pending' AND asset_id IS NOT NULL"); // one open report per asset and kind
        });
        b.Entity<Vendor>(e =>
        {
            e.ToTable("vendors"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.ContactName).HasMaxLength(120); e.Property(x => x.Email).HasMaxLength(254); e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.TaxId).HasMaxLength(40); e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).HasDefaultValue(1);
            e.HasIndex(x => new { x.TenantId, x.Name });
        });
        b.Entity<AssetModel>(e =>
        {
            e.ToTable("asset_models"); e.HasKey(x => x.Id);
            e.Property(x => x.Brand).HasMaxLength(80).IsRequired(); e.Property(x => x.Name).HasMaxLength(120).IsRequired(); e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).HasDefaultValue(1);
            e.HasOne<AssetCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.CategoryId });
        });
        b.Entity<Asset>().HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Asset>().HasOne<AssetModel>().WithMany().HasForeignKey(x => x.ModelId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Asset>().HasOne<Asset>().WithMany().HasForeignKey(x => x.ParentAssetId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Asset>().HasIndex(x => x.ParentAssetId);
        b.Entity<AssetAttachment>(e =>
        {
            e.ToTable("asset_attachments"); e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.FileName).HasMaxLength(120).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.AssetId);
            e.HasIndex(x => x.AssetId).IsUnique().HasFilter("is_primary").HasDatabaseName("ux_asset_attachments_primary"); // one cover photo per asset
        });
        b.Entity<AssetIdentifier>(e =>
        {
            e.ToTable("asset_identifiers"); e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Value).HasMaxLength(64).IsRequired();
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.Kind, x.Value }).IsUnique().HasDatabaseName("ux_asset_identifiers_value"); // a code is used once in an organisation, ever
            e.HasIndex(x => x.AssetId);
        });
        b.Entity<AssetMeterReading>(e =>
        {
            e.ToTable("asset_meter_readings", t => t.HasCheckConstraint("ck_meter_value", "value >= 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Unit).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Value).HasColumnType("numeric(12,1)");
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AssetId, x.ReadAt });
        });
        b.Entity<AssetRenewal>(e =>
        {
            e.ToTable("asset_renewals", t => t.HasCheckConstraint("ck_renewal_remind", "remind_days_before BETWEEN 0 AND 365"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(120);
            e.Property(x => x.Number).HasMaxLength(80);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).HasDefaultValue(1).IsConcurrencyToken();
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.AssetId);
            e.HasIndex(x => new { x.TenantId, x.ExpiresOn }).HasFilter("removed_at IS NULL");
        });
        b.Entity<StockItem>(e =>
        {
            e.ToTable("stock_items", t => { t.HasCheckConstraint("ck_stock_items_min", "min_qty >= 0"); t.HasCheckConstraint("ck_stock_items_avg", "avg_cost >= 0"); });
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(30).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Group).HasMaxLength(60).IsRequired();
            e.Property(x => x.Unit).HasMaxLength(20).IsRequired();
            e.Property(x => x.MinQty).HasColumnType("numeric(12,2)");
            e.Property(x => x.AvgCost).HasColumnType("numeric(18,4)");
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().HasDefaultValue("IDR");
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).HasDefaultValue(1).IsConcurrencyToken();
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        });
        b.Entity<StockBalance>(e =>
        {
            e.ToTable("stock_balances", t => t.HasCheckConstraint("ck_stock_balances_qty", "qty >= 0")); // stock can't go below zero, whatever the application does
            e.HasKey(x => new { x.ItemId, x.LocationId });
            e.Property(x => x.Qty).HasColumnType("numeric(12,2)");
            e.HasOne<StockItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.TenantId);
        });
        b.Entity<StockMovement>(e =>
        {
            e.ToTable("stock_movements", t => t.HasCheckConstraint("ck_stock_movements", "qty <> 0 AND balance_after >= 0 AND cost >= 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Qty).HasColumnType("numeric(12,2)");
            e.Property(x => x.BalanceAfter).HasColumnType("numeric(12,2)");
            e.Property(x => x.Cost).HasColumnType("numeric(18,2)");
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().HasDefaultValue("IDR");
            e.Property(x => x.Reference).HasMaxLength(80);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ActorLabel).HasMaxLength(320);
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.IssuedTo).WithMany().HasForeignKey(x => x.IssuedToUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CostCenter).WithMany().HasForeignKey(x => x.CostCenterId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ItemId, x.Ts });
            e.HasIndex(x => new { x.TenantId, x.Ts });
            e.HasIndex(x => x.IssuedToUserId);
        });
        b.Entity<FuelEntry>(e =>
        {
            e.ToTable("fuel_entries", t =>
            {
                t.HasCheckConstraint("ck_fuel_litres", "litres > 0");
                t.HasCheckConstraint("ck_fuel_amount", "amount >= 0");
                t.HasCheckConstraint("ck_fuel_km", "odometer_km >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Litres).HasColumnType("numeric(8,2)");
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            e.Property(x => x.OdometerKm).HasColumnType("numeric(12,1)");
            e.Property(x => x.Station).HasMaxLength(120);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.VoidReason).HasMaxLength(500);
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AssetAttachment>().WithMany().HasForeignKey(x => x.ReceiptAttachmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AssetId, x.FilledOn });
            e.HasIndex(x => new { x.TenantId, x.FilledOn });
        });
        b.Entity<FinanceSettings>(e =>
        {
            e.ToTable("finance_settings"); e.HasKey(x => x.TenantId);
            e.Property(x => x.CapitalizationThreshold).HasColumnType("numeric(18,2)");
            e.Property(x => x.DefaultMethod).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<DepreciationEntry>(e =>
        {
            e.ToTable("depreciation_entries", t => t.HasCheckConstraint("ck_dep_amount", "amount >= 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.AccumulatedAfter).HasColumnType("numeric(18,2)");
            e.Property(x => x.BookValueAfter).HasColumnType("numeric(18,2)");
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().HasDefaultValue("IDR");
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AssetId, x.Period }).IsUnique(); // one entry per asset and month
            e.HasIndex(x => new { x.TenantId, x.Period });
        });
        b.Entity<FiscalPeriod>(e =>
        {
            e.ToTable("fiscal_periods"); e.HasKey(x => new { x.TenantId, x.Period });
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
        });
        b.Entity<Disposal>(e =>
        {
            e.ToTable("disposals"); e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Proceeds).HasColumnType("numeric(18,2)");
            e.Property(x => x.BookValueAtDisposal).HasColumnType("numeric(18,2)");
            e.Property(x => x.GainLoss).HasColumnType("numeric(18,2)");
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().HasDefaultValue("IDR");
            e.Property(x => x.Note).HasMaxLength(500); e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.AssetId).IsUnique().HasFilter("status = 'Requested'"); // one open request per asset
            e.HasIndex(x => new { x.TenantId, x.Status, x.RequestedAt });
        });
        b.Entity<WorkOrder>(e =>
        {
            e.ToTable("work_orders"); e.HasKey(x => x.Id);
            e.Property(x => x.Number).HasMaxLength(30).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Resolution).HasMaxLength(2000);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.StatusBefore).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ChecklistJson).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(x => x.Version).HasDefaultValue(1).IsConcurrencyToken();
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Assignee).WithMany().HasForeignKey(x => x.AssignedTo).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Status, x.DueDate });
            e.HasIndex(x => new { x.AssetId, x.Status });
            e.HasIndex(x => new { x.ScheduleId, x.DueDate }).IsUnique().HasFilter("schedule_id IS NOT NULL"); // a schedule produces one order per due date
        });
        b.Entity<WorkOrderCost>(e =>
        {
            e.ToTable("work_order_costs", t => t.HasCheckConstraint("ck_wo_cost_nonneg", "amount >= 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Description).HasMaxLength(200).IsRequired();
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.Hours).HasColumnType("numeric(8,2)");
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().HasDefaultValue("IDR");
            e.HasOne<WorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.WorkOrderId);
        });
        b.Entity<MaintenanceSchedule>(e =>
        {
            e.ToTable("maintenance_schedules", t =>
            {
                t.HasCheckConstraint("ck_mnt_every", "every_days BETWEEN 1 AND 3650");
                t.HasCheckConstraint("ck_mnt_every_meter", "every_meter IS NULL OR (every_meter > 0 AND next_due_meter IS NOT NULL AND lead_meter >= 0 AND lead_meter < every_meter)");
            });
            e.Property(x => x.NextDueMeter).HasColumnType("numeric(12,1)");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.ChecklistJson).HasColumnType("jsonb").HasDefaultValue("[]");
            e.Property(x => x.Version).HasDefaultValue(1).IsConcurrencyToken();
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TenantId, x.Active, x.NextDueDate });
            e.HasIndex(x => x.AssetId);
        });
        b.Entity<Stocktake>(e =>
        {
            e.ToTable("stocktakes"); e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => x.TenantId).IsUnique().HasFilter("status = 'Open'"); // one count at a time per organisation
            e.HasIndex(x => new { x.TenantId, x.StartedAt });
        });
        b.Entity<StocktakeItem>(e =>
        {
            e.ToTable("stocktake_items"); e.HasKey(x => x.Id);
            e.Property(x => x.Result).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Resolution).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ResolutionNote).HasMaxLength(500);
            e.HasOne<Stocktake>().WithMany().HasForeignKey(x => x.StocktakeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.StocktakeId, x.AssetId }).IsUnique(); // an asset appears once per count
            e.HasIndex(x => new { x.StocktakeId, x.Result });
        });
        b.Entity<Asset>().HasOne(x => x.Holder).WithMany().HasForeignKey(x => x.HolderUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Asset>().HasIndex(x => new { x.TenantId, x.HolderUserId });
        b.Entity<AssetTagCounter>(e =>
        {
            e.ToTable("asset_tag_counters"); e.HasKey(x => new { x.TenantId, x.Prefix, x.Year });
            e.Property(x => x.Prefix).HasMaxLength(6);
        });
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("users", t =>
            {
                t.HasCheckConstraint("ck_users_email_lower", "email = lower(email)");
                t.HasCheckConstraint("ck_users_name_len", "length(trim(name)) >= 2");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne(x => x.Credential).WithOne().HasForeignKey<UserCredential>(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Profile).WithOne().HasForeignKey<UserProfile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.UserRoles).WithOne(r => r.User).HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.MfaFactors).WithOne().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<UserCredential>(e => { e.ToTable("user_credentials"); e.HasKey(x => x.UserId); e.Property(x => x.PasswordHash).IsRequired(); });
        b.Entity<UserProfile>(e =>
        {
            e.ToTable("user_profiles", t => t.HasCheckConstraint("ck_profile_language", "language in ('en','id')"));
            e.HasKey(x => x.UserId);
        });
        b.Entity<Avatar>(e =>
        {
            e.ToTable("avatars", t =>
            {
                t.HasCheckConstraint("ck_avatar_type", "content_type in ('image/png','image/jpeg','image/webp')");
                t.HasCheckConstraint("ck_avatar_size", "octet_length(bytes) <= 262144");
            });
            e.HasKey(x => x.Id); e.HasIndex(x => x.UserId).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ExternalIdentity>(e =>
        {
            e.ToTable("external_identities"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.Provider, x.Subject }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<EmailVerificationToken>(e =>
        {
            e.ToTable("email_verification_tokens"); e.HasKey(x => x.Id); e.HasIndex(x => x.TokenHash).IsUnique(); e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PasswordResetToken>(e =>
        {
            e.ToTable("password_reset_tokens"); e.HasKey(x => x.Id); e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<MfaFactor>(e =>
        {
            e.ToTable("mfa_factors"); e.HasKey(x => x.Id); e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.UserId, x.Type }).IsUnique();
        });
        b.Entity<MfaRecoveryCode>(e =>
        {
            e.ToTable("mfa_recovery_codes"); e.HasKey(x => x.Id); e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Permission>(e =>
        {
            e.ToTable("permissions", t => t.HasCheckConstraint("ck_permission_key", "key ~ '^[a-z_]+\\.[a-z_]+$'"));
            e.HasKey(x => x.Key);
        });
        b.Entity<Role>(e =>
        {
            e.ToTable("roles"); e.HasKey(x => x.Id); e.HasIndex(x => new { x.TenantId, x.Key }).IsUnique(); e.Property(x => x.Version).HasDefaultValue(1);
            e.HasIndex("TenantId", "Name").IsUnique().HasFilter("archived_at IS NULL");
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<RolePermission>(e =>
        {
            e.ToTable("role_permissions"); e.HasKey(x => new { x.RoleId, x.PermissionKey });
            e.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionKey).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<UserRole>(e =>
        {
            e.ToTable("user_roles"); e.HasKey(x => new { x.UserId, x.RoleId }); e.HasIndex(x => x.RoleId);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Session>(e =>
        {
            e.ToTable("sessions"); e.HasKey(x => x.Id); e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId).HasFilter("revoked_at IS NULL"); e.HasIndex(x => x.AbsoluteExpiresAt);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Invitation>(e =>
        {
            e.ToTable("invitations", t => t.HasCheckConstraint("ck_invitation_email_lower", "email = lower(email)"));
            e.HasKey(x => x.Id); e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Email).IsUnique().HasFilter("status = 'Pending'");
            e.HasMany(x => x.Roles).WithOne().HasForeignKey(r => r.InvitationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<InvitationRole>(e => { e.ToTable("invitation_roles"); e.HasKey(x => new { x.InvitationId, x.RoleId }); });
        b.Entity<AuditEvent>(e =>
        {
            e.ToTable("audit_events"); e.HasKey(x => x.Id); e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MetaJson).HasColumnType("jsonb"); e.Property(x => x.DiffJson).HasColumnType("jsonb");
            e.HasIndex(x => x.Ts).IsDescending(); e.HasIndex(x => new { x.TenantId, x.Ts }).IsDescending(false, true); /* each organisation's audit list, newest first */ e.HasIndex(x => new { x.ActorId, x.Ts }); e.HasIndex(x => new { x.Action, x.Ts }); e.HasIndex(x => new { x.TargetType, x.TargetId });
        });
        b.Entity<SecurityEvent>(e =>
        {
            e.ToTable("security_events"); e.HasKey(x => x.Id); e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.MetaJson).HasColumnType("jsonb");
            e.HasIndex(x => x.Ts).IsDescending(); e.HasIndex(x => new { x.TenantId, x.Ts }).IsDescending(false, true); e.HasIndex(x => x.AcknowledgedAt).HasFilter("acknowledged_at IS NULL"); e.HasIndex(x => new { x.UserId, x.Ts });
        });
        b.Entity<SystemSetting>(e => { e.ToTable("system_settings"); e.HasKey(x => x.Key); e.Property(x => x.ValueJson).HasColumnType("jsonb"); });
        b.Entity<RateLimitBucket>(e => { e.ToTable("rate_limit_buckets"); e.HasKey(x => x.Key); });
        b.Entity<OutboxEmail>(e =>
        {
            e.ToTable("outbox_emails"); e.HasKey(x => x.Id);
            e.Property(x => x.ToAddress).HasMaxLength(320);
            e.Property(x => x.Subject).HasMaxLength(500);
            e.Property(x => x.LastError).HasMaxLength(200);
            e.HasIndex(x => x.NextAttemptAt).HasFilter("sent_at IS NULL AND failed_at IS NULL"); // the dispatcher's claim query
            e.HasIndex(x => new { x.TenantId, x.CreatedAt }); // each organisation's Email Delivery page
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AccessRequest>(e =>
        {
            e.ToTable("access_requests"); e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.HasOne(x => x.Requester).WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.RequesterId, x.RoleId }).IsUnique().HasFilter("status = 'Pending'"); // one open request per person and role
            e.HasIndex(x => new { x.Status, x.CreatedAt });
        });
        b.Entity<AccessReview>(e =>
        {
            e.ToTable("access_reviews"); e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.TenantId).IsUnique().HasFilter("status = 'Open'"); // one open review at a time, per organisation
            e.HasMany(x => x.Items).WithOne(i => i.Review).HasForeignKey(i => i.ReviewId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AccountClosureRequest>(e =>
        {
            e.ToTable("account_closure_requests"); e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.HasIndex(x => x.UserId).IsUnique().HasFilter("status IN ('Pending', 'Approved')"); // one open request per person
            e.HasIndex(x => x.ExecuteAfter).HasFilter("status = 'Approved'"); // the closing worker's due query
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<TenantSetting>(e =>
        {
            e.ToTable("tenant_settings"); e.HasKey(x => new { x.TenantId, x.Key });
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.ValueJson).HasColumnType("jsonb");
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AccessReviewSchedule>(e =>
        {
            e.ToTable("access_review_schedules"); e.HasKey(x => x.Id);
            e.HasIndex(x => x.TenantId).IsUnique(); // one schedule per organisation
            e.HasIndex(x => x.NextRunAt).HasFilter("enabled"); // the scheduler's due query
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AccessReviewItem>(e =>
        {
            e.ToTable("access_review_items"); e.HasKey(x => x.Id);
            e.Property(x => x.Decision).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ReviewId, x.Decision });
            e.HasIndex(x => new { x.ReviewId, x.UserId, x.RoleId }).IsUnique();
        });
        b.Entity<UserIdentity>(e =>
        {
            e.ToTable("user_identities"); e.HasKey(x => x.Id);
            e.Property(x => x.Issuer).HasMaxLength(500).IsRequired();
            e.Property(x => x.Subject).HasMaxLength(255).IsRequired();
            e.Property(x => x.Email).HasMaxLength(320);
            e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique();
            e.HasIndex(x => new { x.UserId, x.Issuer }).IsUnique(); // one identity per person per provider
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Tenant>(e =>
        {
            e.ToTable("tenants"); e.HasKey(x => x.Id);
            e.Property(x => x.Slug).HasMaxLength(40).IsRequired(); e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Slug).IsUnique();
        });
        ConfigureAssets(b);
        foreach (var t in new[] { typeof(User), typeof(Role), typeof(Invitation), typeof(Session), typeof(AuditEvent), typeof(SecurityEvent), typeof(AccessRequest), typeof(AccessReview), typeof(AccessReviewItem),
                                  typeof(AssetCategory), typeof(Location), typeof(CostCenter), typeof(Asset), typeof(AssetEvent), typeof(AssetTagCounter), typeof(AssetAssignment), typeof(AssetRequest), typeof(Stocktake), typeof(StocktakeItem), typeof(WorkOrder), typeof(WorkOrderCost), typeof(MaintenanceSchedule), typeof(FinanceSettings), typeof(DepreciationEntry), typeof(DepreciationAdjustment), typeof(StocktakeSchedule), typeof(ApiKey), typeof(WebhookEndpoint), typeof(WebhookDelivery), typeof(FiscalPeriod), typeof(Disposal), typeof(AssetAttachment), typeof(AssetIdentifier), typeof(Vendor), typeof(AssetModel), typeof(AssetMeterReading), typeof(AssetRenewal), typeof(StockItem), typeof(StockBalance), typeof(StockMovement), typeof(FuelEntry) })
            b.Entity(t).HasOne(typeof(Tenant)).WithMany().HasForeignKey("TenantId").OnDelete(DeleteBehavior.Restrict);
        Filter<AssetCategory>(b); Filter<Location>(b); Filter<CostCenter>(b); Filter<Asset>(b); Filter<AssetEvent>(b); Filter<AssetTagCounter>(b); Filter<AssetAssignment>(b); Filter<AssetRequest>(b); Filter<Stocktake>(b); Filter<StocktakeItem>(b); Filter<WorkOrder>(b); Filter<WorkOrderCost>(b); Filter<MaintenanceSchedule>(b); Filter<FinanceSettings>(b); Filter<DepreciationEntry>(b); Filter<DepreciationAdjustment>(b); Filter<StocktakeSchedule>(b); Filter<ApiKey>(b); Filter<WebhookEndpoint>(b); Filter<WebhookDelivery>(b); Filter<FiscalPeriod>(b); Filter<Disposal>(b); Filter<AssetAttachment>(b); Filter<AssetIdentifier>(b); Filter<Vendor>(b); Filter<AssetModel>(b); Filter<AssetMeterReading>(b); Filter<AssetRenewal>(b); Filter<StockItem>(b); Filter<StockBalance>(b); Filter<StockMovement>(b); Filter<FuelEntry>(b);
        Filter<User>(b); Filter<Role>(b); Filter<Invitation>(b); Filter<Session>(b); Filter<AuditEvent>(b); Filter<SecurityEvent>(b); Filter<AccessRequest>(b); Filter<AccessReview>(b); Filter<AccessReviewItem>(b); Filter<OutboxEmail>(b); Filter<AccessReviewSchedule>(b); Filter<TenantSetting>(b); Filter<AccountClosureRequest>(b);
        foreach (var t in new[] { typeof(User), typeof(Role), typeof(Invitation), typeof(Session), typeof(AuditEvent), typeof(SecurityEvent), typeof(AccessRequest), typeof(AccessReview), typeof(AccessReviewItem) })
            b.Entity(t).HasIndex("TenantId");
    }
}
