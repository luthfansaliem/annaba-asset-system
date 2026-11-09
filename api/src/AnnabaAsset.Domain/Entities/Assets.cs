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
    /// <summary>Who has it right now (null when it is on a shelf). Kept in step with the open <see cref="AssetAssignment"/> inside the same transaction.</summary>
    public Guid? HolderUserId { get; set; }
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
    public User? Holder { get; set; }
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

public enum AssetCondition { Good, Fair, Damaged }

/// <summary>One stretch of someone holding an asset. At most one is open (<see cref="ReturnedAt"/> null) per asset; history is never edited or deleted.</summary>
public class AssetAssignment : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public Guid HolderUserId { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
    public Guid? AssignedBy { get; set; }
    public AssetCondition ConditionOut { get; set; } = AssetCondition.Good;
    public string? NoteOut { get; set; }
    public DateOnly? DueDate { get; set; }
    public DateTimeOffset? ReturnedAt { get; set; }
    public Guid? ReturnedBy { get; set; }
    public AssetCondition? ConditionIn { get; set; }
    public string? NoteIn { get; set; }
    public User? Holder { get; set; }
}

/// <summary>Which status changes are allowed (PRD LCY-001). Checking out and in have their own endpoints and are listed here too, so the rule lives in one place.</summary>
public static class AssetLifecycle
{
    private static readonly Dictionary<AssetStatus, AssetStatus[]> Allowed = new()
    {
        [AssetStatus.InStock] = [AssetStatus.InUse, AssetStatus.InMaintenance, AssetStatus.Lost, AssetStatus.Stolen, AssetStatus.PendingDisposal],
        [AssetStatus.InUse] = [AssetStatus.InStock, AssetStatus.InMaintenance, AssetStatus.Lost, AssetStatus.Stolen],
        [AssetStatus.InMaintenance] = [AssetStatus.InStock, AssetStatus.InUse, AssetStatus.PendingDisposal, AssetStatus.Lost, AssetStatus.Stolen],
        [AssetStatus.PendingDisposal] = [AssetStatus.InStock],
        [AssetStatus.Lost] = [AssetStatus.InStock, AssetStatus.WrittenOff],
        [AssetStatus.Stolen] = [AssetStatus.InStock, AssetStatus.WrittenOff],
    };

    public static bool CanMove(AssetStatus from, AssetStatus to) => Allowed.TryGetValue(from, out var t) && t.Contains(to);
    public static IReadOnlyList<AssetStatus> Targets(AssetStatus from) => Allowed.TryGetValue(from, out var t) ? t : [];
    /// <summary>Moves that need the person to say why (they end up on the timeline and in the audit trail).</summary>
    public static bool NeedsReason(AssetStatus to) => to is AssetStatus.Lost or AssetStatus.Stolen or AssetStatus.PendingDisposal or AssetStatus.WrittenOff or AssetStatus.InMaintenance;
    /// <summary>Statuses an asset can be put into by hand while nobody holds it. Check-out/in own the InUse/InStock pair for held assets.</summary>
    public static bool IsHoldable(AssetStatus s) => s is AssetStatus.InStock or AssetStatus.InUse;
}

public enum AssetRequestKind { NewAsset, ReportDamaged, ReportLost }
public enum AssetRequestStatus { Pending, Approved, Rejected, Cancelled, Fulfilled }

/// <summary>
/// A person asking for equipment, or reporting that something they hold is damaged or lost. An approver decides; approving a report acts on the asset straight away,
/// approving a request waits until a custodian hands a matching asset over (fulfilment).
/// </summary>
public class AssetRequest : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid RequesterId { get; set; }
    public AssetRequestKind Kind { get; set; }
    /// <summary>What kind of asset is wanted (NewAsset only).</summary>
    public Guid? CategoryId { get; set; }
    /// <summary>The asset being reported (reports only).</summary>
    public Guid? AssetId { get; set; }
    public string Reason { get; set; } = "";
    public DateOnly? NeededBy { get; set; }
    public AssetRequestStatus Status { get; set; } = AssetRequestStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? FulfilledAssetId { get; set; }
    public DateTimeOffset? FulfilledAt { get; set; }
    public User? Requester { get; set; }
    public AssetCategory? Category { get; set; }
    public Asset? Asset { get; set; }
}

public enum StocktakeStatus { Open, Closed }
public enum StocktakeResult { Pending, Found, Missing, FoundElsewhere, Damaged }
public enum StocktakeResolution { None, Corrected, MarkedLost, Maintenance, Explained }

/// <summary>A physical count of the register (or part of it). The list of assets expected is frozen when it starts, so what was counted is judged against what was there at that moment.</summary>
public class Stocktake : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    public StocktakeStatus Status { get; set; } = StocktakeStatus.Open;
    public Guid? ScopeLocationId { get; set; }
    public Guid? ScopeCategoryId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public Guid? StartedBy { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
}

public class StocktakeItem : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StocktakeId { get; set; }
    public Guid AssetId { get; set; }
    /// <summary>True for something scanned that wasn't on the frozen list.</summary>
    public bool IsUnexpected { get; set; }
    public Guid? ExpectedLocationId { get; set; }
    public StocktakeResult Result { get; set; } = StocktakeResult.Pending;
    public Guid? FoundLocationId { get; set; }
    public DateTimeOffset? CountedAt { get; set; }
    public Guid? CountedBy { get; set; }
    public string? Note { get; set; }
    public StocktakeResolution Resolution { get; set; } = StocktakeResolution.None;
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedBy { get; set; }
    public string? ResolutionNote { get; set; }
    public Asset? Asset { get; set; }
}
