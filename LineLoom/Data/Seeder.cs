using System.Text.Json;
using LineLoom.Domain;
using LineLoom.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Data;

public static class Permissions
{
    public const string ConfigEdit = "config.edit";
    public const string MastersEdit = "masters.edit";
    public const string UsersEdit = "users.edit";
    public const string OrdersEdit = "orders.edit";
    public const string TnaTemplates = "tna.templates";
    public const string TnaUpdate = "tna.update";
    public const string TnaApprove = "tna.approve";
    public const string AuditView = "audit.view";
    public const string PlanningEdit = "planning.edit";

    public static readonly string[] All = { ConfigEdit, MastersEdit, UsersEdit, OrdersEdit, TnaTemplates, TnaUpdate, TnaApprove, AuditView, PlanningEdit };
}

public static class Seeder
{
    public static async Task SeedAsync(IServiceProvider sp, string adminPassword)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LineLoomDbContext>();
        await db.Database.MigrateAsync();

        var tenant = await db.Tenants.FirstOrDefaultAsync();
        if (tenant is null)
        {
            tenant = new Tenant { Name = "Default company", CreatedAt = DateTime.UtcNow };
            db.Tenants.Add(tenant);
            await db.SaveChangesAsync();
        }
        CurrentUser.DefaultTenantId = tenant.Id;   // login page runs before any claim exists

        // Upgrade step for databases seeded before Release 2: planners need the planning permission.
        foreach (var r in await db.Roles.Where(r => r.Name == "Master planner" || r.Name == "Factory planner").ToListAsync())
        {
            var perms = JsonSerializer.Deserialize<List<string>>(r.PermissionsJson) ?? new();
            if (!perms.Contains(Permissions.PlanningEdit)) { perms.Add(Permissions.PlanningEdit); r.PermissionsJson = JsonSerializer.Serialize(perms); }
        }
        await db.SaveChangesAsync();
        await UpgradeStepLibraryAsync(db);

        if (await db.Roles.AnyAsync()) return;     // already seeded

        string Perms(params string[] p) => JsonSerializer.Serialize(p);
        var roles = new[]
        {
            new Role { Name = "Admin", PermissionsJson = Perms("*") },
            new Role { Name = "Master planner", PermissionsJson = Perms(Permissions.OrdersEdit, Permissions.MastersEdit, Permissions.PlanningEdit) },
            new Role { Name = "Factory planner", PermissionsJson = Perms(Permissions.OrdersEdit, Permissions.MastersEdit, Permissions.PlanningEdit) },
            new Role { Name = "Merchandiser", PermissionsJson = Perms(Permissions.OrdersEdit, Permissions.TnaTemplates, Permissions.TnaUpdate, Permissions.TnaApprove) },
            new Role { Name = "TnA executive", PermissionsJson = Perms(Permissions.TnaUpdate) },
            new Role { Name = "Management", PermissionsJson = Perms(Permissions.AuditView) },
        };
        db.Roles.AddRange(roles);
        var team = new Team { Name = "Merchandising" };
        db.Teams.AddRange(team, new Team { Name = "Planning" }, new Team { Name = "Sourcing" }, new Team { Name = "Production" });
        await db.SaveChangesAsync();

        var admin = new AppUser { Username = "admin", Name = "Administrator", Email = "admin@example.com", EmpId = "E0001",
            Status = UserStatus.Active, RoleId = roles[0].Id, TeamId = team.Id };
        admin.PasswordHash = new PasswordHasher<AppUser>().HashPassword(admin, adminPassword);
        db.Users.Add(admin);

        db.AccountConfigs.Add(new AccountConfig());
        db.AutoplanConfigs.Add(new AutoplanConfig
        {
            SoftConstraintsJson = JsonSerializer.Serialize(new[] { new { constraint = "Delivery date", priority = 3 }, new { constraint = "Number of splits", priority = 2 } })
        });

        // Minimal starter master data so the system is usable immediately; replace with real data via the screens/import.
        db.Attributes.AddRange(
            new MasterAttribute { Type = "PRODUCT_TYPE", Code = "TSH", Name = "T-Shirt" },
            new MasterAttribute { Type = "PRODUCT_TYPE", Code = "PLO", Name = "Polo" },
            new MasterAttribute { Type = "PRODUCT_TYPE", Code = "TRS", Name = "Trousers" },
            new MasterAttribute { Type = "SEASON", Code = "SS27", Name = "Spring/Summer 2027" });
        var cluster = new Cluster { Code = "LK", Name = "Sri Lanka" };
        db.Clusters.Add(cluster);
        await db.SaveChangesAsync();
    }

    /// <summary>The TnA step master list, in the prototype's order (name, stage, default critical, plan anchor).</summary>
    public static readonly (string Name, TnaStage Stage, bool Critical, string? Anchor)[] StepLibrary =
    {
        ("Order Receipt", TnaStage.OrderBooking, true, null),
        ("Fabric Booking", TnaStage.OrderBooking, false, null),
        ("Fabric ETA", TnaStage.PreProduction, true, null),
        ("Trim Approval", TnaStage.PreProduction, true, null),
        ("Fit Sample Approval", TnaStage.PreProduction, true, null),
        ("PP Sample Approval", TnaStage.PreProduction, true, null),
        ("Fabric Inhouse", TnaStage.PreProduction, true, null),
        ("Sewing Trim Inhouse", TnaStage.PreProduction, true, null),
        ("Fabric Quality Approval", TnaStage.PreProduction, true, null),
        ("Bulk Cutting/ PCD/ Planned Cutting Date", TnaStage.Production, true, "PCD"),
        ("PSD/ Production Start Date/ Sewing Start Date", TnaStage.Production, true, "PSD"),
        ("PED/ Production End Date/ Sewing End Date", TnaStage.Production, true, "PED"),
        ("Final Inspection", TnaStage.PostProduction, true, null),
        ("Ex-factory/ Shipment Date/ Cut off/ Vessel Forwarding", TnaStage.PostProduction, true, null),
        ("Greige Booking", TnaStage.OrderBooking, false, null),
        ("Fabric MRL", TnaStage.PreProduction, true, null),
        ("Interlining MRL", TnaStage.PreProduction, false, null),
        ("Trim MRL", TnaStage.PreProduction, true, null),
        ("Drop Dead Date For Trim Indent Release", TnaStage.PreProduction, false, null),
        ("Polybag And Carton Booking Date", TnaStage.PreProduction, false, null),
        ("Interlining Compatibility Report", TnaStage.PreProduction, false, null),
        ("Thread Compatibility Report", TnaStage.PreProduction, false, null),
        ("GCR Report", TnaStage.PreProduction, false, null),
        ("Needle Compatibility Report", TnaStage.PreProduction, false, null),
        ("Fabric RM Approval", TnaStage.PreProduction, true, null),
        ("Colour And Strikeoff Submission - R1", TnaStage.PreProduction, true, null),
        ("Colour And Strikeoff Comments - R1", TnaStage.PreProduction, true, null),
        ("Colour And Strikeoff Submission - R2", TnaStage.PreProduction, false, null),
        ("Colour And Strikeoff Comments - R2", TnaStage.PreProduction, false, null),
        ("Fit Submission - R1", TnaStage.PreProduction, true, null),
        ("Fit Comments - R1", TnaStage.PreProduction, true, null),
        ("Fit Submission - R2", TnaStage.PreProduction, false, null),
        ("Fit Comments - R2", TnaStage.PreProduction, false, null),
        ("3D Cad Approval", TnaStage.PreProduction, false, null),
        ("FOB Submission", TnaStage.PreProduction, true, null),
        ("FOB Approval", TnaStage.PreProduction, true, null),
        ("Embroidery Submission", TnaStage.PreProduction, false, null),
        ("Embroidery Approval", TnaStage.PreProduction, false, null),
        ("Wash Submission", TnaStage.PreProduction, false, null),
        ("Wash Approval", TnaStage.PreProduction, false, null),
        ("Print Submission", TnaStage.PreProduction, false, null),
        ("Print Approval", TnaStage.PreProduction, false, null),
        ("Trim Submission", TnaStage.PreProduction, true, null),
        ("Bulk Shadeband Submission", TnaStage.PreProduction, true, null),
        ("Bulk Shadeband Approval", TnaStage.PreProduction, true, null),
        ("FPT Submission", TnaStage.PreProduction, false, null),
        ("FPT Approval", TnaStage.PreProduction, false, null),
        ("PP Sample Submission", TnaStage.PreProduction, true, null),
        ("GPT Submission", TnaStage.PreProduction, false, null),
        ("GPT Approval", TnaStage.PreProduction, false, null),
        ("Bulk Fabric Ex-Mill", TnaStage.PreProduction, true, null),
        ("Packing Trim Inhouse", TnaStage.PreProduction, true, null),
        ("Production Package Date", TnaStage.PreProduction, true, null),
        ("Pre Production Meeting", TnaStage.PreProduction, true, null),
        ("Size Set Date", TnaStage.PreProduction, true, null),
        ("Marker Preparation", TnaStage.PreProduction, true, null),
        ("TOP Submission", TnaStage.Production, true, null),
        ("TOP Approval", TnaStage.Production, true, null),
        ("Finishing And Packing Start", TnaStage.Production, true, null),
        ("Finishing and Packing End", TnaStage.Production, true, null),
        ("Buyer Audit", TnaStage.PostProduction, true, null)
    };

    /// <summary>Earlier names of the same steps (first seed and the previous prototype), renamed in place so existing templates keep their steps.</summary>
    private static readonly Dictionary<string, string> OldStepNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Order received"] = "Order Receipt", ["Fabric booking"] = "Fabric Booking", ["Fit sample approval"] = "Fit Sample Approval",
        ["Pre-production sample approval"] = "PP Sample Approval", ["Fabric in-house"] = "Fabric Inhouse", ["Trims in-house"] = "Sewing Trim Inhouse",
        ["Trims Inhouse"] = "Sewing Trim Inhouse", ["Pattern & marker"] = "Marker Preparation", ["PP meeting"] = "Pre Production Meeting",
        ["Cutting start (PCD)"] = "Bulk Cutting/ PCD/ Planned Cutting Date", ["Bulk Cutting / PCD"] = "Bulk Cutting/ PCD/ Planned Cutting Date",
        ["Sewing start (PSD)"] = "PSD/ Production Start Date/ Sewing Start Date", ["PSD / Sewing Start"] = "PSD/ Production Start Date/ Sewing Start Date",
        ["Sewing end (PED)"] = "PED/ Production End Date/ Sewing End Date", ["PED / Sewing End"] = "PED/ Production End Date/ Sewing End Date",
        ["Final inspection"] = "Final Inspection", ["Ex-factory"] = "Ex-factory/ Shipment Date/ Cut off/ Vessel Forwarding",
    };

    /// <summary>Brings the step master list up to the current list on every start: renames old names, adds missing steps, and sets stage, critical flag, anchor and order. Steps not in the list are kept (templates may use them) and sorted after it.</summary>
    public static async Task UpgradeStepLibraryAsync(LineLoomDbContext db)
    {
        var existing = await db.TnaStepLibrary.ToListAsync();
        foreach (var l in existing)
            if (OldStepNames.TryGetValue(l.Name.Trim(), out var nn) && existing.All(x => !x.Name.Equals(nn, StringComparison.OrdinalIgnoreCase))) l.Name = nn;
        for (var i = 0; i < StepLibrary.Length; i++)
        {
            var (name, stage, critical, anchor) = StepLibrary[i];
            var row = existing.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (row is null) { row = new TnaStepLibrary { Name = name }; db.TnaStepLibrary.Add(row); existing.Add(row); }
            row.Stage = stage; row.DefaultCritical = critical; row.Anchor = anchor; row.Seq = i + 1;
        }
        var extra = StepLibrary.Length;
        foreach (var l in existing.Where(x => StepLibrary.All(s => !s.Name.Equals(x.Name, StringComparison.OrdinalIgnoreCase))).OrderBy(x => x.Name)) l.Seq = ++extra;
        await db.SaveChangesAsync();
    }
}
