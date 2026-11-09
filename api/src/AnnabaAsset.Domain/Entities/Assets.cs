namespace AnnabaAsset.Domain.Entities;

/// <summary>Broad phase of an asset's life (PRD §6.4). Procurement → Operational → Retirement.</summary>
public enum AssetStage { Procurement, Operational, Retirement }

/// <summary>Specific status inside a stage. Phase 1 uses InStock, InUse and Retired; the rest are ready for the lifecycle slice.</summary>
public enum AssetStatus { Requested, Approved, Ordered, Received, InStock, InUse, InMaintenance, PendingDisposal, Disposed, Lost, Stolen, WrittenOff, Retired }

public enum CustomFieldType { Text, Number, Date, Select, Bool }

/// <summary>A kind of asset (e.g. Laptop). Forms a tree; the code prefix feeds the asset tag (IT-2026-000123).</summary>
public class AssetCategory : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>2–6 upper-case letters or digits. Fixed once an asset uses the category.</summary>
    public string CodePrefix { get; set; } = "";
    public int? DefaultUsefulLifeMonths { get; set; }
    public bool RequiresMaintenance { get; set; }
    /// <summary>JSON array of <c>{key,label,type,required,options[]}</c>; validated when assets are saved.</summary>
    public string CustomFieldDefsJson { get; set; } = "[]";
    public DateTimeOffset? ArchivedAt { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A place: branch > building > floor > room. Forms a tree.</summary>
public class Location : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? ParentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Type { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public class CostCenter : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset? ArchivedAt { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>The asset register entry. Never hard-deleted: archiving keeps the history.</summary>
public class Asset : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Unique per tenant, assigned on creation, never changed.</summary>
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid CategoryId { get; set; }
    public string? SerialNo { get; set; }
    public AssetStage Stage { get; set; } = AssetStage.Operational;
    public AssetStatus Status { get; set; } = AssetStatus.InStock;
    public Guid? LocationId { get; set; }
    public Guid? CostCenterId { get; set; }
    public DateOnly? AcquisitionDate { get; set; }
    public decimal? AcquisitionCost { get; set; }
    public string Currency { get; set; } = "IDR";
    public DateOnly? WarrantyUntil { get; set; }
    public string? Notes { get; set; }
    public string CustomFieldsJson { get; set; } = "{}";
    public int Version { get; set; } = 1;
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public AssetCategory? Category { get; set; }
    public Location? Location { get; set; }
    public CostCenter? CostCenter { get; set; }
}

/// <summary>Append-only timeline of what happened to an asset.</summary>
public class AssetEvent : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public long Id { get; set; }
    public Guid AssetId { get; set; }
    public DateTimeOffset Ts { get; set; }
    public Guid? ActorId { get; set; }
    public string ActorLabel { get; set; } = "";
    public string Type { get; set; } = "";
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string? Reason { get; set; }
    public string? MetaJson { get; set; }
}

/// <summary>Last sequence number issued per (tenant, prefix, year). Bumped inside the transaction that creates the asset.</summary>
public class AssetTagCounter : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public string Prefix { get; set; } = "";
    public int Year { get; set; }
    public int Last { get; set; }
}
