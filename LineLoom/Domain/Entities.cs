using System.ComponentModel.DataAnnotations;

namespace LineLoom.Domain;

// ---------- enums (stored as strings) ----------
public enum EfficiencyMode { Multiplicative, Absolute }
public enum OrgLevel { Plant, Floor, Department, Section, Module }
public enum UserStatus { Active, Archived }
public enum OrderType { Confirmed, Provisional }
public enum OrderStatus { Active, Shipped }
public enum OplStatus { Open, Closed }
public enum TemplateStatus { Draft, Complete }
/// <summary>The four stages of the TnA step master list, in their display order.</summary>
public enum TnaStage { OrderBooking, PreProduction, Production, PostProduction }
public enum StepStatus { NotStarted, InProgress, Done }
public enum ApprovalStatus { Pending, Approved, Rejected }
public enum JobStatus { Queued, Running, Succeeded, Failed }

// ---------- base ----------
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(50)] public string Plan { get; set; } = "Standard";
    public string? SettingsJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ---------- 1. Organisation and capacity ----------
public class Cluster : Entity
{
    [MaxLength(30)] public string Code { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    public List<Factory> Factories { get; set; } = new();
}

public class Factory : Entity
{
    public Guid? ClusterId { get; set; }
    public Cluster? Cluster { get; set; }
    [MaxLength(30)] public string Code { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(200)] public string? Location { get; set; }
    [MaxLength(100)] public string TimeZone { get; set; } = "Asia/Colombo";
    public EfficiencyMode EfficiencyMode { get; set; } = EfficiencyMode.Multiplicative;
    public decimal DefaultEfficiency { get; set; } = 60m;
    public int OperatorCount { get; set; }
    public List<Line> Lines { get; set; } = new();
    public List<OrgNode> OrgNodes { get; set; } = new();
    public List<FactoryProductType> ProductTypes { get; set; } = new();
}

public class OrgNode : Entity
{
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
    public Guid? ParentId { get; set; }
    public OrgNode? Parent { get; set; }
    public OrgLevel Level { get; set; }
    [MaxLength(200)] public string Name { get; set; } = "";
}

public class Line : Entity
{
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
    public Guid? OrgNodeId { get; set; }
    public OrgNode? OrgNode { get; set; }
    [MaxLength(30)] public string Code { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    public int DefaultOperators { get; set; } = 24;
    public decimal DefaultHours { get; set; } = 10;
    public bool IsActive { get; set; } = true;
    /// <summary>Optimistic-locking version (NFR concurrency); bumped on every plan write to the line.</summary>
    [ConcurrencyCheck] public int Version { get; set; }
}

public class LineCalendar : Entity
{
    public Guid LineId { get; set; }
    public Line? Line { get; set; }
    public DateOnly Date { get; set; }
    public decimal Hours { get; set; }
    public int Operators { get; set; }
    public int QualityInspectors { get; set; }
    public int Ironmen { get; set; }
    public int Helpers { get; set; }
    public bool IsWorkingDay { get; set; } = true;
    [MaxLength(500)] public string? Note { get; set; }
}

public class Holiday : Entity
{
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
    public DateOnly Date { get; set; }
    [MaxLength(200)] public string Name { get; set; } = "";
}

public class ShiftPattern : Entity
{
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
    public DayOfWeek Weekday { get; set; }
    public decimal Hours { get; set; }
}

public class MachineAvailability : Entity
{
    public Guid LineId { get; set; }
    public Line? Line { get; set; }
    public DateOnly Date { get; set; }
    [MaxLength(100)] public string MachineType { get; set; } = "";
    public int Count { get; set; }
}

public class UomMapping : Entity
{
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
    [MaxLength(100)] public string Department { get; set; } = "";
    [MaxLength(50)] public string Uom { get; set; } = "";
}

// ---------- 2. Master data and rules ----------
public class MasterAttribute : Entity
{
    [MaxLength(50)] public string Type { get; set; } = "";   // PRODUCT_TYPE, BUYER, SEASON ...
    [MaxLength(50)] public string Code { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(500)] public string? Description { get; set; }
}

public class FactoryProductType : Entity
{
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
    public Guid ProductTypeId { get; set; }
    public MasterAttribute? ProductType { get; set; }
}

public class LineProductEfficiency : Entity
{
    public Guid LineId { get; set; }
    public Line? Line { get; set; }
    public Guid ProductTypeId { get; set; }
    public MasterAttribute? ProductType { get; set; }
    public decimal EfficiencyPct { get; set; }
    public DateOnly EffectiveFrom { get; set; }
}

public class LearningCurve : Entity
{
    [MaxLength(200)] public string Name { get; set; } = "";
    public List<LearningCurveDay> Days { get; set; } = new();
}

public class LearningCurveDay : Entity
{
    public Guid LearningCurveId { get; set; }
    public LearningCurve? LearningCurve { get; set; }
    public int DayNo { get; set; }
    public decimal EfficiencyPct { get; set; }
}

public class AccountConfig : Entity
{
    /// <summary>Order TnA Level, e.g. "Buyer+Style+PO+Color". Levels from coarse to fine: Buyer, Style, PO, Color.</summary>
    [MaxLength(100)] public string OtlVariation { get; set; } = "Buyer+Style+PO+Color";
    [MaxLength(100)] public string OplVariation { get; set; } = "Buyer+Style+PO+Color";
    public int SewingEndBufferDays { get; set; } = 7;
    [MaxLength(50)] public string DateFromPlanMode { get; set; } = "Automatic";
    [MaxLength(50)] public string TnaTargetMode { get; set; } = "FirstStep";
    public int TnaSlightMajorDays { get; set; } = 3;
    public int EarlyOnTimeDays { get; set; } = 3;
    public decimal HlOverloadHours { get; set; } = 8;
    public bool ApprovalsEnabled { get; set; } = true;
}

public class AutoplanConfig : Entity
{
    public string? SoftConstraintsJson { get; set; }
    public int MaxOplsPerRun { get; set; } = 20;
    public int SolverSecondsPerOpl { get; set; } = 30;
}

// ---------- 3. People and access ----------
public class Team : Entity
{
    [MaxLength(200)] public string Name { get; set; } = "";
}

public class Role : Entity
{
    [MaxLength(100)] public string Name { get; set; } = "";
    /// <summary>JSON array of permission keys, e.g. ["orders.view","config.edit"].</summary>
    public string PermissionsJson { get; set; } = "[]";
}

public class AppUser : Entity
{
    [MaxLength(100)] public string Username { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(50)] public string? EmpId { get; set; }
    [MaxLength(200)] public string? Email { get; set; }
    [MaxLength(50)] public string? Phone { get; set; }
    [MaxLength(500)] public string PasswordHash { get; set; } = "";
    public UserStatus Status { get; set; } = UserStatus.Archived;
    public Guid? TeamId { get; set; }
    public Team? Team { get; set; }
    public Guid? RoleId { get; set; }
    public Role? Role { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    public List<UserFactory> Factories { get; set; } = new();
    public List<UserBuyer> Buyers { get; set; } = new();
}

public class UserFactory : Entity
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
}

public class UserBuyer : Entity
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public Guid BuyerId { get; set; }
    public MasterAttribute? Buyer { get; set; }
}

// ---------- 4. Orders and planning ----------
public class OrderHeader : Entity
{
    [MaxLength(300)] public string OrderKey { get; set; } = "";    // BUYER:STYLE:PO:COLOR
    public OrderType TypeOfOrder { get; set; } = OrderType.Confirmed;
    public Guid BuyerId { get; set; }
    public MasterAttribute? Buyer { get; set; }
    [MaxLength(100)] public string Style { get; set; } = "";
    [MaxLength(100)] public string? Season { get; set; }
    [MaxLength(100)] public string BuyerPo { get; set; } = "";
    [MaxLength(100)] public string Color { get; set; } = "";
    public OrderStatus Status { get; set; } = OrderStatus.Active;
    [MaxLength(100)] public string? ErpRef { get; set; }
    public List<OrderProduct> Products { get; set; } = new();
    public List<OrderPoLine> PoLines { get; set; } = new();
    public List<OrderSize> Sizes { get; set; } = new();
    public List<OrderSplit> Splits { get; set; } = new();
    public List<TnaStep> TnaSteps { get; set; } = new();
    public Guid? TnaTemplateId { get; set; }
    public TnaTemplate? TnaTemplate { get; set; }
    /// <summary>Order TnA number: assigned the first time a TnA is assigned and kept for life. Shown as OTN-000123.</summary>
    public int? TnaNo { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public string? TnaId => TnaNo is { } n ? $"OTN-{n:D6}" : null;
    /// <summary>Quantity, delivery date or SMV changed after the order was planned. Shown red on the Line Level Board until someone runs Sync.</summary>
    public bool ItemsUpdated { get; set; }
}

/// <summary>Process boards: a planner's change to a derived process strip (cutting, embroidery, washing, finishing) —
/// moved to another resource and/or shifted by some days from where the sewing plan puts it.</summary>
public class ProcessStripOverride : Entity
{
    [MaxLength(30)] public string Process { get; set; } = "";
    public Guid StripId { get; set; }
    public Strip? Strip { get; set; }
    /// <summary>Resource number within the strip's factory (1-based), or null to keep the default resource.</summary>
    public int? ResourceNo { get; set; }
    public int ShiftDays { get; set; }
}

public class OrderProduct : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    public Guid ProductTypeId { get; set; }
    public MasterAttribute? ProductType { get; set; }
    public decimal Smv { get; set; }
    public int DefaultManpower { get; set; }
}

public class OrderPoLine : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    [MaxLength(100)] public string OcsNo { get; set; } = "";
    [MaxLength(200)] public string? Destination { get; set; }
    [MaxLength(50)] public string? ShipmentMode { get; set; }
    public DateOnly DeliveryDate { get; set; }
    public DateOnly? OrderDate { get; set; }
    public decimal TolerancePct { get; set; }
    public int OrderQty { get; set; }
    public int ShippableQty { get; set; }
}

/// <summary>Order quantity per size (the import has one row per size).</summary>
public class OrderSize : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    [MaxLength(50)] public string Size { get; set; } = "";
    public int Qty { get; set; }
    public int Seq { get; set; }
}

public class OrderSplit : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    public Guid FactoryId { get; set; }
    public Factory? Factory { get; set; }
    public decimal SplitPct { get; set; }
    public int Qty { get; set; }
}

public class Opl : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    public Guid OrderSplitId { get; set; }
    public OrderSplit? OrderSplit { get; set; }
    public Guid ProductTypeId { get; set; }
    public MasterAttribute? ProductType { get; set; }
    [MaxLength(100)] public string UserOplId { get; set; } = "";
    public DateOnly DeliveryDate { get; set; }
    public int Qty { get; set; }
    public int ShippableQty { get; set; }
    public decimal? EfficiencyOverride { get; set; }
    public decimal? OverridingFactor { get; set; }
    public Guid? LearningCurveId { get; set; }
    public LearningCurve? LearningCurve { get; set; }
    public OplStatus Status { get; set; } = OplStatus.Open;
}

public class Strip : Entity
{
    public Guid OplId { get; set; }
    public Opl? Opl { get; set; }
    public Guid LineId { get; set; }
    public Line? Line { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public int Qty { get; set; }
    public int SequenceOnLine { get; set; }
    public decimal? EfficiencyOverride { get; set; }
    public decimal? OverridingFactor { get; set; }
    [MaxLength(1000)] public string? Note { get; set; }
    public Guid? LearningCurveId { get; set; }
    public LearningCurve? LearningCurve { get; set; }
    public int Version { get; set; }
    public List<StripDay> Days { get; set; } = new();
}

public class StripDay : Entity
{
    public Guid StripId { get; set; }
    public Strip? Strip { get; set; }
    public DateOnly Date { get; set; }
    public int PlannedQty { get; set; }
    public decimal PlannedEffPct { get; set; }
    public int? ActualQty { get; set; }
}

public class ProcessMap : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    public List<ProcessMapStep> Steps { get; set; } = new();
}

public class ProcessMapStep : Entity
{
    public Guid ProcessMapId { get; set; }
    public ProcessMap? ProcessMap { get; set; }
    [MaxLength(200)] public string ProcessName { get; set; } = "";
    public decimal WorkContent { get; set; }
    [MaxLength(50)] public string Uom { get; set; } = "";
    public int Seq { get; set; }
}

public class ProducedQty : Entity
{
    public Guid OplId { get; set; }
    public Opl? Opl { get; set; }
    public Guid LineId { get; set; }
    public Line? Line { get; set; }
    public DateOnly Date { get; set; }
    [MaxLength(100)] public string Department { get; set; } = "Sewing";
    public int Qty { get; set; }
}

public class MaterialLine : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    [MaxLength(100)] public string ArticleCode { get; set; } = "";
    [MaxLength(200)] public string? ArticleName { get; set; }
    public decimal RequiredQty { get; set; }
    [MaxLength(50)] public string? BomUom { get; set; }
    public decimal InhouseQty { get; set; }
    [MaxLength(200)] public string? Supplier { get; set; }
}

// ---------- 5. TnA ----------
public class TnaStepLibrary : Entity
{
    [MaxLength(200)] public string Name { get; set; } = "";
    public TnaStage Stage { get; set; }
    public bool DefaultCritical { get; set; }
    /// <summary>PCD / PSD / PED when this step's date comes from the plan (date-from-plan, TN-R1).</summary>
    [MaxLength(10)] public string? Anchor { get; set; }
    /// <summary>Position in the master list (templates list the steps by stage, then this order).</summary>
    public int Seq { get; set; }
}

public class TnaTemplate : Entity
{
    [MaxLength(200)] public string Name { get; set; } = "";
    public Guid? FactoryId { get; set; }
    public Factory? Factory { get; set; }
    public Guid? BuyerId { get; set; }
    public MasterAttribute? Buyer { get; set; }
    public TemplateStatus Status { get; set; } = TemplateStatus.Draft;
    public int TotalDurationDays { get; set; }
    public List<TnaTemplateStep> Steps { get; set; } = new();
}

public class TnaTemplateStep : Entity
{
    public Guid TemplateId { get; set; }
    public TnaTemplate? Template { get; set; }
    public Guid LibraryStepId { get; set; }
    public TnaStepLibrary? LibraryStep { get; set; }
    public int Seq { get; set; }
    public int DurationDays { get; set; }
    /// <summary>A step can have several pre-requisites; it starts after the latest one finishes.</summary>
    public List<TnaTemplateStepPrereq> Prereqs { get; set; } = new();
    /// <summary>People in charge, copied onto the order's step when the template is assigned.</summary>
    public List<TnaTemplateStepPerson> People { get; set; } = new();
    public Guid? TeamId { get; set; }
    public Team? Team { get; set; }
    public bool Critical { get; set; }
    public int BuildAllowanceDays { get; set; }
}

public class TnaTemplateStepPrereq : Entity
{
    public Guid TemplateStepId { get; set; }
    public TnaTemplateStep? TemplateStep { get; set; }
    public Guid PrerequisiteStepId { get; set; }
    public TnaTemplateStep? PrerequisiteStep { get; set; }
}

public class TnaTemplateStepPerson : Entity
{
    public Guid TemplateStepId { get; set; }
    public TnaTemplateStep? TemplateStep { get; set; }
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
}

public class TnaStep : Entity
{
    public Guid OrderId { get; set; }
    public OrderHeader? Order { get; set; }
    public Guid TemplateStepId { get; set; }
    public TnaTemplateStep? TemplateStep { get; set; }
    public int Seq { get; set; }
    public Guid? ResponsibleTeamId { get; set; }
    public Team? ResponsibleTeam { get; set; }
    public DateOnly TargetDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public DateOnly? DateFromPlan { get; set; }
    public DateOnly? CompletedDate { get; set; }
    public StepStatus Status { get; set; } = StepStatus.NotStarted;
    [MaxLength(1000)] public string? DelayReason { get; set; }
    [MaxLength(2000)] public string? AdditionalDetails { get; set; }
    public List<TnaStepPerson> People { get; set; } = new();
}

public class TnaStepPerson : Entity
{
    public Guid TnaStepId { get; set; }
    public TnaStep? TnaStep { get; set; }
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
}

public class ApprovalRequest : Entity
{
    public Guid TnaStepId { get; set; }
    public TnaStep? TnaStep { get; set; }
    public Guid RequestedById { get; set; }
    public AppUser? RequestedBy { get; set; }
    public DateOnly CurrentTarget { get; set; }
    public DateOnly RequestedTarget { get; set; }
    [MaxLength(1000)] public string? Reason { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public Guid? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
    [MaxLength(1000)] public string? DecisionComment { get; set; }
}

// ---------- 6. System ----------
public class AuditLog
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public DateTime At { get; set; }
    public Guid? UserId { get; set; }
    [MaxLength(100)] public string? UserName { get; set; }
    [MaxLength(100)] public string? Role { get; set; }
    public Guid? OrderId { get; set; }
    [MaxLength(100)] public string? OrderKey { get; set; }
    [MaxLength(100)] public string Entity { get; set; } = "";
    [MaxLength(100)] public string? EntityId { get; set; }
    [MaxLength(100)] public string Action { get; set; } = "";
    [MaxLength(50)] public string ActionType { get; set; } = "";   // CREATE / UPDATE / DELETE / ...
    [MaxLength(1000)] public string? Impact { get; set; }
    [MaxLength(300)] public string? Device { get; set; }
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
}

public class BackgroundTask : Entity
{
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(100)] public string Action { get; set; } = "";
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public string? ResultJson { get; set; }
}

public class LineLoadingSnapshot : Entity
{
    public DateOnly SnapshotDate { get; set; }
    public Guid LineId { get; set; }
    public DateOnly Date { get; set; }
    public Guid? OplId { get; set; }
    public int PlannedQty { get; set; }
}

public class Notification : Entity
{
    public Guid UserId { get; set; }
    [MaxLength(50)] public string Type { get; set; } = "";
    public string? PayloadJson { get; set; }
    public DateTime? ReadAt { get; set; }
}
