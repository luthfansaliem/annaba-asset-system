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
    public Guid? VendorId { get; set; }
    public Guid? ModelId { get; set; }
    /// <summary>The asset this one is a part of (a disk in a server). At most five levels deep, never a loop.</summary>
    public Guid? ParentAssetId { get; set; }
    /// <summary>Who has it right now (null when it is on a shelf). Kept in step with the open <see cref="AssetAssignment"/> inside the same transaction.</summary>
    public Guid? HolderUserId { get; set; }
    public DateOnly? AcquisitionDate { get; set; }
    public decimal? AcquisitionCost { get; set; }
    public string Currency { get; set; } = "IDR";
    public DateOnly? WarrantyUntil { get; set; }
    public string? Notes { get; set; }
    /// <summary>Finance policy (PRD FIN-001). None means the asset is not depreciated.</summary>
    public DepreciationMethod DepreciationMethod { get; set; } = DepreciationMethod.None;
    public int? UsefulLifeMonths { get; set; }
    public decimal ResidualValue { get; set; }
    public DateOnly? DepreciationStart { get; set; }
    public FiscalGroup FiscalGroup { get; set; } = FiscalGroup.None;
    /// <summary>StraightLine or DecliningBalance for the fiscal schedule (buildings: straight line only).</summary>
    public DepreciationMethod FiscalMethod { get; set; } = DepreciationMethod.None;
    public string CustomFieldsJson { get; set; } = "{}";
    /// <summary>What the asset's meter counts (odometer in km, hour meter in hours). Set by the first reading and fixed after that.</summary>
    public MeterUnit MeterUnit { get; set; } = MeterUnit.None;
    /// <summary>The latest reading, kept in step with the newest <see cref="AssetMeterReading"/> inside the same transaction.</summary>
    public decimal? MeterValue { get; set; }
    public DateTimeOffset? MeterReadAt { get; set; }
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
    /// <summary>"BA-2026-000012": the number on the handover receipt (berita acara serah terima). Empty on assignments made before receipts existed.</summary>
    public string? ReceiptNo { get; set; }
    /// <summary>When the person confirmed they received the asset.</summary>
    public DateTimeOffset? AcknowledgedAt { get; set; }
    /// <summary>Set when this assignment began as a transfer from another person.</summary>
    public Guid? TransferredFromUserId { get; set; }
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
    /// <summary>Set when only a random share of the assets in scope were picked for counting (a spot check).</summary>
    public int? SamplePercent { get; set; }
    /// <summary>How many assets were in scope before sampling.</summary>
    public int? ScopeTotal { get; set; }
    /// <summary>The recurring schedule that started this count, if any.</summary>
    public Guid? ScheduleId { get; set; }
}

/// <summary>A count that starts by itself every so many months (PRD STK-006), optionally as a random spot check.</summary>
public class StocktakeSchedule : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    public Guid? LocationId { get; set; }
    public Guid? CategoryId { get; set; }
    public int? SamplePercent { get; set; }
    public int EveryMonths { get; set; } = 3;
    public DateOnly NextDueDate { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset? LastRunAt { get; set; }
    public Guid? LastStocktakeId { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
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

public enum WorkOrderKind { Corrective, Preventive }
public enum WorkOrderPriority { Low, Medium, High, Urgent }
public enum WorkOrderStatus { Open, Assigned, InProgress, Completed, Closed, Cancelled }
public enum WorkOrderCostKind { Labor, Parts, Vendor, Other }

/// <summary>A piece of maintenance work on one asset (PRD MNT-001…006). Corrective when something broke, preventive when a schedule asked for it.</summary>
public class WorkOrder : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>WO-2026-000001, numbered per organisation and year.</summary>
    public string Number { get; set; } = "";
    public Guid AssetId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public WorkOrderKind Kind { get; set; }
    public WorkOrderPriority Priority { get; set; } = WorkOrderPriority.Medium;
    public WorkOrderStatus Status { get; set; } = WorkOrderStatus.Open;
    public Guid? RequestedBy { get; set; }
    public Guid? AssignedTo { get; set; }
    public DateOnly? DueDate { get; set; }
    public Guid? ScheduleId { get; set; }
    /// <summary>JSON array of <c>{text, done}</c> steps, copied from the schedule's checklist.</summary>
    public string ChecklistJson { get; set; } = "[]";
    /// <summary>What the asset's status was before this work put it into maintenance (null if this work did not move it).</summary>
    public AssetStatus? StatusBefore { get; set; }
    public string? Resolution { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public int Version { get; set; } = 1;
    public Asset? Asset { get; set; }
    public User? Assignee { get; set; }
}

public class WorkOrderCost : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkOrderId { get; set; }
    public WorkOrderCostKind Kind { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "IDR";
    public decimal? Hours { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}

/// <summary>
/// Asks for preventive work every N days and, optionally, every so many km or hours on the asset's meter, whichever comes first.
/// The scheduler turns each due date into a work order a few days ahead; a meter reading that reaches the due reading (less the lead) does the same straight away.
/// </summary>
public class MaintenanceSchedule : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public string Title { get; set; } = "";
    public int EveryDays { get; set; }
    public int LeadDays { get; set; } = 7;
    public DateOnly NextDueDate { get; set; }
    public bool Active { get; set; } = true;
    public WorkOrderPriority Priority { get; set; } = WorkOrderPriority.Medium;
    public string ChecklistJson { get; set; } = "[]";
    public Guid? AssignedTo { get; set; }
    public DateOnly? LastGeneratedFor { get; set; }
    /// <summary>Also due every so many units on the asset's meter (km or hours). Null: by date only.</summary>
    public int? EveryMeter { get; set; }
    /// <summary>How many units before <see cref="NextDueMeter"/> the work order is raised.</summary>
    public int LeadMeter { get; set; }
    /// <summary>The meter reading at which the next service falls due. Set whenever <see cref="EveryMeter"/> is.</summary>
    public decimal? NextDueMeter { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public int Version { get; set; } = 1;
    public Asset? Asset { get; set; }
}

public enum MeterUnit { None, Km, Hours }

/// <summary>One reading of an asset's odometer or hour meter. Written once, never edited; readings only go up unless the meter itself was replaced.</summary>
public class AssetMeterReading : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public MeterUnit Unit { get; set; }
    public decimal Value { get; set; }
    /// <summary>When the meter showed this value (may be a little before it was entered).</summary>
    public DateTimeOffset ReadAt { get; set; }
    /// <summary>The meter was replaced or reset, so this reading may be lower than the one before.</summary>
    public bool MeterReplaced { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}

/// <summary>What kind of paper with an end date an asset carries. The vehicle kinds follow Indonesian practice (STNK, annual tax, KIR).</summary>
public enum RenewalKind { Registration, RoadTax, Inspection, Insurance, Permit, Other }

/// <summary>
/// A document or permit that expires and has to be renewed: a vehicle's STNK, annual tax, KIR test, insurance, an operating permit.
/// Renewing moves the end date on (the old date stays on the asset's timeline); removing keeps the row for the record.
/// </summary>
public class AssetRenewal : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public RenewalKind Kind { get; set; }
    /// <summary>Optional name, required for <see cref="RenewalKind.Other"/> (e.g. "Izin operasi genset").</summary>
    public string? Title { get; set; }
    /// <summary>Policy, certificate or plate number.</summary>
    public string? Number { get; set; }
    public DateOnly ExpiresOn { get; set; }
    /// <summary>Start reminding this many days before it expires.</summary>
    public int RemindDaysBefore { get; set; } = 30;
    public string? Notes { get; set; }
    /// <summary>The end date a reminder was last sent for; a new end date gets its own reminder.</summary>
    public DateOnly? RemindedFor { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedBy { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public Asset? Asset { get; set; }
}

/// <summary>
/// One fuel fill (BBM) of a vehicle: litres, what it cost, the odometer at the pump and an optional receipt photo (kept with the asset's files as a Receipt).
/// Entries are not edited; a wrong one is voided with a reason and stays on the record.
/// </summary>
public class FuelEntry : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public DateOnly FilledOn { get; set; }
    public decimal Litres { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "IDR";
    /// <summary>The odometer when the tank was filled. Km per litre comes from the distance between fills.</summary>
    public decimal OdometerKm { get; set; }
    public string? Station { get; set; }
    public string? Note { get; set; }
    public Guid? ReceiptAttachmentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? VoidedAt { get; set; }
    public Guid? VoidedBy { get; set; }
    public string? VoidReason { get; set; }
    public Asset? Asset { get; set; }
}

public enum DepreciationMethod { None, StraightLine, DecliningBalance }
/// <summary>Indonesian tax asset groups (PMK-96/PMK.03/2009). Used only for the fiscal (tax) depreciation report; commercial depreciation is separate.</summary>
public enum FiscalGroup { None, Group1, Group2, Group3, Group4, BuildingPermanent, BuildingNonPermanent }
public enum DisposalKind { Sold, Donated, Scrapped, Lost }
public enum DisposalStatus { Requested, Approved, Rejected }
public enum PeriodStatus { Open, Closed }

/// <summary>Finance rules for one organisation: assets costing less than the threshold are tracked but not depreciated.</summary>
public class FinanceSettings : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public decimal CapitalizationThreshold { get; set; }
    public DepreciationMethod DefaultMethod { get; set; } = DepreciationMethod.StraightLine;
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>One month's depreciation for one asset. Written once; a closed period never changes.</summary>
public class DepreciationEntry : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    /// <summary>First day of the month it belongs to.</summary>
    public DateOnly Period { get; set; }
    public decimal Amount { get; set; }
    public decimal AccumulatedAfter { get; set; }
    public decimal BookValueAfter { get; set; }
    public DepreciationMethod Method { get; set; }
    public string Currency { get; set; } = "IDR";
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Asset? Asset { get; set; }
}

/// <summary>
/// A correction to depreciation that was already booked in a closed month. The closed month never changes: the correction is a new, signed line booked in the current (open) month,
/// pointing back at the month it corrects. Positive adds depreciation, negative takes some back. Written once, never edited.
/// </summary>
public class DepreciationAdjustment : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    /// <summary>The open month the correction is booked in.</summary>
    public DateOnly Period { get; set; }
    /// <summary>The closed month it corrects.</summary>
    public DateOnly CorrectsPeriod { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "IDR";
    public string Reason { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Asset? Asset { get; set; }
}

public class FiscalPeriod : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public DateOnly Period { get; set; }
    public PeriodStatus Status { get; set; } = PeriodStatus.Open;
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
}

/// <summary>Taking an asset out of the books. Requested by whoever manages the asset, decided by someone with finance authority (never the same person).</summary>
public class Disposal : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public DisposalKind Kind { get; set; }
    public DateOnly DisposalDate { get; set; }
    public decimal Proceeds { get; set; }
    public string Currency { get; set; } = "IDR";
    public string? Note { get; set; }
    public DisposalStatus Status { get; set; } = DisposalStatus.Requested;
    public Guid? RequestedBy { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public decimal? BookValueAtDisposal { get; set; }
    public decimal? GainLoss { get; set; }
    public Asset? Asset { get; set; }
}

/// <summary>Receipt: a fuel receipt photo or PDF. Kept with the asset but listed with its fuel entry, not among the asset's files, and never the cover.</summary>
public enum AttachmentKind { Photo, Document, Receipt }

/// <summary>A picture or paper that belongs to an asset (invoice, warranty, manual). Stored with the asset's data; always served back as an exact type, never sniffed.</summary>
public class AssetAttachment : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public AttachmentKind Kind { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string? Description { get; set; }
    /// <summary>The photo shown next to the asset in lists (at most one per asset).</summary>
    public bool IsPrimary { get; set; }
    public byte[] Bytes { get; set; } = [];
    public string Sha256 { get; set; } = "";
    public DateTimeOffset UploadedAt { get; set; }
    public Guid? UploadedBy { get; set; }
}

/// <summary>Who an asset was bought from or is serviced by.</summary>
public class Vendor : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    public string? ContactName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? TaxId { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A make and model within a category (e.g. Laptop → Dell Latitude 5440), so similar assets are entered the same way.</summary>
public class AssetModel : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid CategoryId { get; set; }
    public string Brand { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Notes { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public enum IdentifierKind { RfidEpc }
public enum IdentifierStatus { Active, Retired }

/// <summary>
/// A code on a physical tag that points at an asset, next to the asset's own <see cref="Asset.Tag"/> (the EPC of an RFID chip). Reading it identifies the asset and nothing more.
/// An asset can have several over its life (a chip is replaced) but one is active at a time; a code is unique in an organisation and is never reused once it has been paired.
/// </summary>
public class AssetIdentifier : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssetId { get; set; }
    public IdentifierKind Kind { get; set; } = IdentifierKind.RfidEpc;
    /// <summary>Upper-case hexadecimal, no separators.</summary>
    public string Value { get; set; } = "";
    public IdentifierStatus Status { get; set; } = IdentifierStatus.Active;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
    public Guid? RetiredBy { get; set; }
}

/// <summary>
/// A consumable kept in stock rather than tracked one by one: stationery (ATK), protective equipment (APD), mess and cleaning supplies.
/// Quantities live per location in <see cref="StockBalance"/>; every change is a <see cref="StockMovement"/>.
/// </summary>
public class StockItem : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Unique per organisation, upper case (e.g. ATK-KERTAS-A4, APD-HELM).</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Free grouping shown as a filter: "ATK", "APD", "Mess", "Kebersihan"…</summary>
    public string Group { get; set; } = "";
    /// <summary>pcs, rim, box, pasang, liter…</summary>
    public string Unit { get; set; } = "";
    /// <summary>Reorder level across all locations; below it the item counts as low.</summary>
    public decimal MinQty { get; set; }
    /// <summary>Moving average cost per unit, updated by receipts that carry a price. Hidden without <c>assets.view_cost</c>.</summary>
    public decimal AvgCost { get; set; }
    public string Currency { get; set; } = "IDR";
    public string? Notes { get; set; }
    /// <summary>When the total fell below <see cref="MinQty"/> and the low-stock note went out; cleared when it is back at or above.</summary>
    public DateTimeOffset? LowSince { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}

/// <summary>How many of an item are at one location. Never negative; changed only together with a <see cref="StockMovement"/>.</summary>
public class StockBalance : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid ItemId { get; set; }
    public Guid LocationId { get; set; }
    public decimal Qty { get; set; }
    public Location? Location { get; set; }
}

public enum StockMovementKind { Receipt, Issue, TransferOut, TransferIn, Adjustment }

/// <summary>One change to a stock balance. Append-only: a mistake is put right with a new movement, never by editing this one.</summary>
public class StockMovement : ITenantScoped
{
    public Guid TenantId { get; set; } = Tenant.DefaultId;
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ItemId { get; set; }
    public Guid LocationId { get; set; }
    public StockMovementKind Kind { get; set; }
    /// <summary>Signed: positive adds stock, negative takes it away.</summary>
    public decimal Qty { get; set; }
    public decimal BalanceAfter { get; set; }
    /// <summary>The value moved (receipt price, or the average cost for what went out). Always zero or more.</summary>
    public decimal Cost { get; set; }
    public string Currency { get; set; } = "IDR";
    /// <summary>Delivery note, PO or memo number.</summary>
    public string? Reference { get; set; }
    /// <summary>Who received it (APD to a worker).</summary>
    public Guid? IssuedToUserId { get; set; }
    /// <summary>Which department the use is charged to.</summary>
    public Guid? CostCenterId { get; set; }
    /// <summary>Links the two rows of a transfer.</summary>
    public Guid? TransferId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset Ts { get; set; }
    public Guid? CreatedBy { get; set; }
    public string ActorLabel { get; set; } = "";
    public StockItem? Item { get; set; }
    public Location? Location { get; set; }
    public User? IssuedTo { get; set; }
    public CostCenter? CostCenter { get; set; }
}
