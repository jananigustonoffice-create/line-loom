using System.Linq.Expressions;
using LineLoom.Domain;
using LineLoom.Services;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Data;

public class LineLoomDbContext : DbContext
{
    private readonly ICurrentUser _user;
    public LineLoomDbContext(DbContextOptions<LineLoomDbContext> options, ICurrentUser user) : base(options) => _user = user;

    // Read per query by EF, so each request filters by its own tenant.
    public Guid CurrentTenantId => _user.TenantId;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Cluster> Clusters => Set<Cluster>();
    public DbSet<Factory> Factories => Set<Factory>();
    public DbSet<OrgNode> OrgNodes => Set<OrgNode>();
    public DbSet<Line> Lines => Set<Line>();
    public DbSet<LineCalendar> LineCalendars => Set<LineCalendar>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<ShiftPattern> ShiftPatterns => Set<ShiftPattern>();
    public DbSet<MachineAvailability> MachineAvailabilities => Set<MachineAvailability>();
    public DbSet<UomMapping> UomMappings => Set<UomMapping>();
    public DbSet<MasterAttribute> Attributes => Set<MasterAttribute>();
    public DbSet<FactoryProductType> FactoryProductTypes => Set<FactoryProductType>();
    public DbSet<LineProductEfficiency> LineProductEfficiencies => Set<LineProductEfficiency>();
    public DbSet<LearningCurve> LearningCurves => Set<LearningCurve>();
    public DbSet<LearningCurveDay> LearningCurveDays => Set<LearningCurveDay>();
    public DbSet<AccountConfig> AccountConfigs => Set<AccountConfig>();
    public DbSet<AutoplanConfig> AutoplanConfigs => Set<AutoplanConfig>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserFactory> UserFactories => Set<UserFactory>();
    public DbSet<UserBuyer> UserBuyers => Set<UserBuyer>();
    public DbSet<OrderHeader> Orders => Set<OrderHeader>();
    public DbSet<OrderProduct> OrderProducts => Set<OrderProduct>();
    public DbSet<OrderPoLine> OrderPoLines => Set<OrderPoLine>();
    public DbSet<OrderSplit> OrderSplits => Set<OrderSplit>();
    public DbSet<Opl> Opls => Set<Opl>();
    public DbSet<Strip> Strips => Set<Strip>();
    public DbSet<StripDay> StripDays => Set<StripDay>();
    public DbSet<ProcessStripOverride> ProcessStripOverrides => Set<ProcessStripOverride>();
    public DbSet<ProcessMap> ProcessMaps => Set<ProcessMap>();
    public DbSet<ProcessMapStep> ProcessMapSteps => Set<ProcessMapStep>();
    public DbSet<ProducedQty> ProducedQtys => Set<ProducedQty>();
    public DbSet<MaterialLine> MaterialLines => Set<MaterialLine>();
    public DbSet<TnaStepLibrary> TnaStepLibrary => Set<TnaStepLibrary>();
    public DbSet<TnaTemplate> TnaTemplates => Set<TnaTemplate>();
    public DbSet<TnaTemplateStep> TnaTemplateSteps => Set<TnaTemplateStep>();
    public DbSet<TnaTemplateStepPrereq> TnaTemplateStepPrereqs => Set<TnaTemplateStepPrereq>();
    public DbSet<TnaTemplateStepPerson> TnaTemplateStepPeople => Set<TnaTemplateStepPerson>();
    public DbSet<OrderSize> OrderSizes => Set<OrderSize>();
    public DbSet<TnaStep> TnaSteps => Set<TnaStep>();
    public DbSet<TnaStepPerson> TnaStepPeople => Set<TnaStepPerson>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<BackgroundTask> BackgroundTasks => Set<BackgroundTask>();
    public DbSet<LineLoadingSnapshot> LineLoadingSnapshots => Set<LineLoadingSnapshot>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OrderBookEntry> OrderBook => Set<OrderBookEntry>();
    public DbSet<OrderBookMonth> OrderBookMonths => Set<OrderBookMonth>();
    public DbSet<OrderBookMaster> OrderBookMasters => Set<OrderBookMaster>();
    public DbSet<ForecastUpload> ForecastUploads => Set<ForecastUpload>();
    public DbSet<ForecastLine> ForecastLines => Set<ForecastLine>();
    public DbSet<ForecastBudget> ForecastBudgets => Set<ForecastBudget>();
    public DbSet<ForecastCategoryPlan> ForecastCategoryPlans => Set<ForecastCategoryPlan>();
    public DbSet<ForecastSetting> ForecastSettings => Set<ForecastSetting>();
    public DbSet<PlanLine> PlanLines => Set<PlanLine>();
    public DbSet<PlanRow> PlanRows => Set<PlanRow>();
    public DbSet<CutHistory> CutHistory => Set<CutHistory>();
    public DbSet<PoSize> PoSizes => Set<PoSize>();
    public DbSet<PlanHoliday> PlanHolidays => Set<PlanHoliday>();
    public DbSet<PlanCalendarYear> PlanCalendarYears => Set<PlanCalendarYear>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        b.Properties<decimal>().HavePrecision(18, 4);
    }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        // Tenant isolation: every tenant-owned table is filtered by the signed-in user's tenant (TC-003).
        foreach (var t in mb.Model.GetEntityTypes().Where(t => typeof(Entity).IsAssignableFrom(t.ClrType) || t.ClrType == typeof(AuditLog)).ToList())
        {
            var p = Expression.Parameter(t.ClrType, "e");
            var body = Expression.Equal(Expression.Property(p, nameof(Entity.TenantId)),
                Expression.Property(Expression.Constant(this), nameof(CurrentTenantId)));
            mb.Entity(t.ClrType).HasQueryFilter(Expression.Lambda(body, p));
            mb.Entity(t.ClrType).HasIndex(nameof(Entity.TenantId));
        }

        // SQL Server forbids multiple cascade paths: restrict by default, cascade only on true children below.
        foreach (var fk in mb.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;

        mb.HasSequence<int>("TnaNoSeq");   // order TnA numbers are never reused, even across deletes
        mb.Entity<OrderHeader>().HasIndex(x => new { x.TenantId, x.TnaNo }).IsUnique().HasFilter("[TnaNo] IS NOT NULL");
        mb.Entity<Tenant>().HasIndex(x => x.Name).IsUnique();
        mb.Entity<Factory>().HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        mb.Entity<Line>().HasIndex(x => new { x.FactoryId, x.Code }).IsUnique();
        mb.Entity<MasterAttribute>().HasIndex(x => new { x.TenantId, x.Type, x.Code }).IsUnique();
        mb.Entity<Team>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        mb.Entity<AppUser>().HasIndex(x => new { x.TenantId, x.Username }).IsUnique();
        mb.Entity<OrderHeader>().HasIndex(x => new { x.TenantId, x.OrderKey }).IsUnique();   // idempotent imports
        mb.Entity<Strip>().HasIndex(x => new { x.LineId, x.StartDate });
        mb.Entity<StripDay>().HasIndex(x => x.Date);
        mb.Entity<TnaStep>().HasIndex(x => new { x.TargetDate, x.Status });
        mb.Entity<AuditLog>().HasIndex(x => new { x.OrderId, x.At });
        mb.Entity<AuditLog>().HasIndex(x => x.At);
        mb.Entity<LineLoadingSnapshot>().HasIndex(x => new { x.SnapshotDate, x.LineId });

        mb.Entity<Strip>().HasMany(s => s.Days).WithOne(d => d.Strip).HasForeignKey(d => d.StripId).OnDelete(DeleteBehavior.Cascade);
        // a process-board change belongs to its sewing strip: unloading / merging the strip drops it
        mb.Entity<ProcessStripOverride>().HasOne(x => x.Strip).WithMany().HasForeignKey(x => x.StripId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<ProcessStripOverride>().HasIndex(x => new { x.StripId, x.Process }).IsUnique();
        mb.Entity<LearningCurve>().HasMany(c => c.Days).WithOne(d => d.LearningCurve).HasForeignKey(d => d.LearningCurveId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<ProcessMap>().HasMany(c => c.Steps).WithOne(d => d.ProcessMap).HasForeignKey(d => d.ProcessMapId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<TnaStep>().HasMany(s => s.People).WithOne(d => d.TnaStep).HasForeignKey(d => d.TnaStepId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<TnaTemplate>().HasMany(s => s.Steps).WithOne(d => d.Template).HasForeignKey(d => d.TemplateId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<TnaTemplateStep>().HasMany(s => s.Prereqs).WithOne(d => d.TemplateStep).HasForeignKey(d => d.TemplateStepId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<TnaTemplateStepPrereq>().HasOne(d => d.PrerequisiteStep).WithMany().HasForeignKey(d => d.PrerequisiteStepId).OnDelete(DeleteBehavior.NoAction);
        mb.Entity<TnaTemplateStep>().HasMany(s => s.People).WithOne(d => d.TemplateStep).HasForeignKey(d => d.TemplateStepId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<OrderHeader>().HasMany(o => o.Sizes).WithOne(d => d.Order).HasForeignKey(d => d.OrderId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<OrderHeader>().HasMany(o => o.Products).WithOne(d => d.Order).HasForeignKey(d => d.OrderId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<OrderHeader>().HasMany(o => o.PoLines).WithOne(d => d.Order).HasForeignKey(d => d.OrderId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<OrderHeader>().HasMany(o => o.Splits).WithOne(d => d.Order).HasForeignKey(d => d.OrderId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<OrderHeader>().HasMany(o => o.TnaSteps).WithOne(d => d.Order).HasForeignKey(d => d.OrderId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<AppUser>().HasMany(u => u.Factories).WithOne(d => d.User).HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        // All Order Book (SL / International): one row per MIE PO per region; months are its children
        mb.Entity<OrderBookEntry>().HasIndex(x => new { x.TenantId, x.Region, x.MiePo }).IsUnique();
        mb.Entity<OrderBookEntry>().HasIndex(x => new { x.Region, x.RequiredDate });
        mb.Entity<OrderBookEntry>().HasMany(o => o.Months).WithOne(d => d.Entry).HasForeignKey(d => d.EntryId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<OrderBookMonth>().HasIndex(x => new { x.EntryId, x.Month }).IsUnique();
        mb.Entity<OrderBookMaster>().HasIndex(x => new { x.TenantId, x.Kind, x.Name }).IsUnique();
        mb.Entity<ForecastUpload>().HasIndex(x => new { x.TenantId, x.Region, x.SnapshotDate });
        mb.Entity<ForecastUpload>().HasMany(u => u.Lines).WithOne(l => l.Upload).HasForeignKey(l => l.UploadId).OnDelete(DeleteBehavior.Cascade);
        mb.Entity<ForecastLine>().HasIndex(x => x.UploadId);
        mb.Entity<ForecastBudget>().HasIndex(x => new { x.TenantId, x.Region, x.Month }).IsUnique();
        mb.Entity<ForecastCategoryPlan>().HasIndex(x => new { x.TenantId, x.Region, x.CategoryNumber }).IsUnique();
        mb.Entity<ForecastSetting>().HasIndex(x => new { x.TenantId, x.Region }).IsUnique();
        mb.Entity<PlanLine>().HasIndex(x => new { x.TenantId, x.Factory, x.Name }).IsUnique();
        mb.Entity<PlanLine>().HasMany(l => l.Rows).WithOne(r => r.Line).HasForeignKey(r => r.LineId);
        mb.Entity<PlanRow>().HasIndex(x => new { x.LineId, x.Seq });
        mb.Entity<CutHistory>().HasIndex(x => new { x.LineId, x.Date });
        mb.Entity<PoSize>().HasIndex(x => new { x.TenantId, x.MiePo }).IsUnique();
        mb.Entity<PlanHoliday>().HasIndex(x => new { x.TenantId, x.Region, x.Date }).IsUnique();
        mb.Entity<PlanCalendarYear>().HasIndex(x => new { x.TenantId, x.Region, x.Year }).IsUnique();
        mb.Entity<AppUser>().HasMany(u => u.Buyers).WithOne(d => d.User).HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var who = _user.UserName ?? "system";
        // whichever screen changes the quantities of a plan order, the pieces done that day are kept
        foreach (var e in ChangeTracker.Entries<PlanRow>().Where(x => x.State == EntityState.Modified).ToList())
        {
            int Added(string field) => (int)e.Property(field).CurrentValue! - (int)e.Property(field).OriginalValue!;
            var done = new CutHistory
            {
                LineId = e.Entity.LineId, RowId = e.Entity.Id, Date = DateOnly.FromDateTime(DateTime.Now),
                Cut = Added(nameof(PlanRow.CutQty)), Sent = Added(nameof(PlanRow.SentQty)), Received = Added(nameof(PlanRow.ReceivedQty)), Fed = Added(nameof(PlanRow.InputQty)),
            };
            var firstCopy = e.Property(x => x.SheetOutput).OriginalValue == null && e.Entity.SheetOutput != null;
            if (firstCopy) continue;
            if (done.Cut != 0 || done.Sent != 0 || done.Received != 0 || done.Fed != 0) CutHistory.Add(done);
        }
        foreach (var e in ChangeTracker.Entries<Entity>())
        {
            if (e.State == EntityState.Added)
            {
                if (e.Entity.TenantId == Guid.Empty) e.Entity.TenantId = _user.TenantId;
                e.Entity.CreatedAt = now; e.Entity.CreatedBy = who;
            }
            else if (e.State == EntityState.Modified) { e.Entity.UpdatedAt = now; e.Entity.UpdatedBy = who; }
        }
        foreach (var a in ChangeTracker.Entries<AuditLog>().Where(x => x.State == EntityState.Added))
            if (a.Entity.TenantId == Guid.Empty) a.Entity.TenantId = _user.TenantId;
        return base.SaveChangesAsync(ct);
    }
}
