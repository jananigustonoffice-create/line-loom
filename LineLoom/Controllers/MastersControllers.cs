using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

// ---------------- GH-14 Order Attributes ----------------
public class AttributesVm
{
    public string Type { get; set; } = "PRODUCT_TYPE";
    public PagedResult<MasterAttribute> Page { get; set; } = new();
    public MasterAttribute? Editing { get; set; }
    public string? Q { get; set; }
    public Dictionary<string, int> Counts { get; set; } = new();
    /// <summary>Per attribute: orders, factories and TnA templates that use it.</summary>
    public Dictionary<Guid, (int Orders, int Factories, int Templates)> Usage { get; set; } = new();
}

public class AttributesController : AppController
{
    public static readonly (string Key, string Label)[] Types = { ("PRODUCT_TYPE", "Product type"), ("BUYER", "Buyer"), ("SEASON", "Season") };
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public AttributesController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    private IQueryable<MasterAttribute> Filtered(string type, string? q)
    {
        var a = _db.Attributes.Where(x => x.Type == type);
        if (!string.IsNullOrWhiteSpace(q)) a = a.Where(x => x.Name.Contains(q) || x.Code.Contains(q) || (x.Description != null && x.Description.Contains(q)));
        return a;
    }

    private async Task<Dictionary<Guid, (int Orders, int Factories, int Templates)>> UsageAsync(string type, List<MasterAttribute> items)
    {
        var ids = items.Select(a => a.Id).ToList(); var names = items.Select(a => a.Name).ToList();
        var r = items.ToDictionary(a => a.Id, _ => (Orders: 0, Factories: 0, Templates: 0));
        if (type == "BUYER")
        {
            var o = await _db.Orders.Where(x => ids.Contains(x.BuyerId)).GroupBy(x => x.BuyerId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var t = await _db.TnaTemplates.Where(x => x.BuyerId != null && ids.Contains(x.BuyerId.Value)).GroupBy(x => x.BuyerId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            foreach (var id in ids) r[id] = (o.GetValueOrDefault(id), 0, t.GetValueOrDefault(id));
        }
        else if (type == "PRODUCT_TYPE")
        {
            var o = await _db.OrderProducts.Where(x => ids.Contains(x.ProductTypeId)).GroupBy(x => x.ProductTypeId).Select(g => new { g.Key, N = g.Select(p => p.OrderId).Distinct().Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var f = await _db.FactoryProductTypes.Where(x => ids.Contains(x.ProductTypeId)).GroupBy(x => x.ProductTypeId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            foreach (var id in ids) r[id] = (o.GetValueOrDefault(id), f.GetValueOrDefault(id), 0);
        }
        else
        {
            var o = await _db.Orders.Where(x => x.Season != null && names.Contains(x.Season)).GroupBy(x => x.Season!).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            foreach (var a in items) r[a.Id] = (o.GetValueOrDefault(a.Name), 0, 0);
        }
        return r;
    }

    public async Task<IActionResult> Index(string type = "PRODUCT_TYPE", string? q = null, Guid? edit = null, bool add = false, int page = 1, int pageSize = 20)
    {
        if (!Types.Any(t => t.Key == type)) type = "PRODUCT_TYPE";
        var paged = await Filtered(type, q).OrderBy(a => a.Name).ToPagedAsync(page, pageSize);
        return View(new AttributesVm
        {
            Type = type, Q = q, Page = paged,
            Editing = edit is null ? (add ? new MasterAttribute { Type = type } : null) : await _db.Attributes.FirstOrDefaultAsync(x => x.Id == edit),
            Counts = await _db.Attributes.GroupBy(a => a.Type).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N),
            Usage = await UsageAsync(type, paged.Items),
        });
    }

    public async Task<IActionResult> Export(string type = "PRODUCT_TYPE", string? q = null)
    {
        var items = await Filtered(type, q).OrderBy(a => a.Name).ToListAsync();
        var use = await UsageAsync(type, items);
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Attributes");
        var head = new[] { "Code", "Name", "Description", "Orders" };
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Range(1, 1, 1, head.Length).Style.Font.Bold = true;
        for (var r = 0; r < items.Count; r++) { var a = items[r]; ws.Cell(r + 2, 1).Value = a.Code; ws.Cell(r + 2, 2).Value = a.Name; ws.Cell(r + 2, 3).Value = a.Description ?? ""; ws.Cell(r + 2, 4).Value = use[a.Id].Orders; }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{type.ToLowerInvariant()}.xlsx");
    }

    /// <summary>"Bulk add": one per line, Code, Name, Description (comma or tab separated, e.g. pasted from Excel). All or nothing.</summary>
    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> BulkAdd(string type, string? text)
    {
        if (!Types.Any(t => t.Key == type)) return BadRequest();
        var rows = (text ?? "").Split('\n').Select(l => l.Trim('\r', ' ')).Where(l => l != "").Select(l => l.Split(new[] { ',', '\t' }).Select(x => x.Trim()).ToArray())
            .Select(p => (Code: p[0].ToUpperInvariant(), Name: p.Length > 1 && p[1] != "" ? p[1] : p[0], Desc: p.Length > 2 ? string.Join(", ", p.Skip(2)) : null)).ToList();
        if (rows.Count == 0) { this.Fail("Paste at least one line: Code, Name, Description."); return RedirectToAction(nameof(Index), new { type }); }
        var existing = (await _db.Attributes.Where(a => a.Type == type).Select(a => a.Code).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dup = rows.Where((r, i) => existing.Contains(r.Code) || rows.FindIndex(x => x.Code.Equals(r.Code, StringComparison.OrdinalIgnoreCase)) != i).Select(r => r.Code).Distinct().ToList();
        if (dup.Count > 0) { this.Fail($"Nothing added. Duplicate codes: {string.Join(", ", dup)}"); return RedirectToAction(nameof(Index), new { type }); }
        if (rows.Any(r => r.Code.Length > 50 || r.Name.Length > 200)) { this.Fail("Codes can be up to 50 characters and names up to 200."); return RedirectToAction(nameof(Index), new { type }); }
        foreach (var r in rows) _db.Attributes.Add(new MasterAttribute { Type = type, Code = r.Code, Name = r.Name, Description = string.IsNullOrWhiteSpace(r.Desc) ? null : r.Desc });
        _audit.Record("Attribute", null, "Bulk added attributes", "CREATE", $"{type}: {rows.Count} ({string.Join(", ", rows.Take(5).Select(r => r.Code))}{(rows.Count > 5 ? "..." : "")})");
        await _db.SaveChangesAsync(); this.Success($"{rows.Count} added");
        return RedirectToAction(nameof(Index), new { type });
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> Save(Guid? id, string type, string code, string name, string? description)
    {
        code = (code ?? "").Trim().ToUpperInvariant(); name = (name ?? "").Trim();
        if (code == "" || name == "") { this.Fail("Code and name are required."); return RedirectToAction(nameof(Index), new { type }); }
        if (await _db.Attributes.AnyAsync(a => a.Type == type && a.Code == code && a.Id != id)) { this.Fail("This code already exists."); return RedirectToAction(nameof(Index), new { type }); }   // US-023
        var a = id is null ? new MasterAttribute { Type = type } : await _db.Attributes.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        a.Code = code; a.Name = name; a.Description = description;
        if (id is null) _db.Attributes.Add(a);
        _audit.Record("Attribute", a.Id.ToString(), id is null ? "Added attribute" : "Edited attribute", id is null ? "CREATE" : "UPDATE", $"{type} {code} {name}");
        await _db.SaveChangesAsync(); this.Success("Saved.");
        return RedirectToAction(nameof(Index), new { type });
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var a = await _db.Attributes.FirstOrDefaultAsync(x => x.Id == id); if (a is null) return NotFound();
        var orders = a.Type == "SEASON" ? await _db.Orders.CountAsync(o => o.Season == a.Name)
            : await _db.Orders.CountAsync(o => o.BuyerId == id || o.Products.Any(p => p.ProductTypeId == id));
        if (orders > 0) { this.Fail($"Used by {orders} orders, so it cannot be deleted. Change those orders first."); return RedirectToAction(nameof(Index), new { type = a.Type }); }   // US-023
        if (await _db.Opls.AnyAsync(p => p.ProductTypeId == id) || await _db.TnaTemplates.AnyAsync(t => t.BuyerId == id))
        { this.Fail($"'{a.Name}' is used by planning lines or TnA templates and cannot be deleted."); return RedirectToAction(nameof(Index), new { type = a.Type }); }
        // factory allocations and buyer access go with it
        _db.FactoryProductTypes.RemoveRange(await _db.FactoryProductTypes.Where(p => p.ProductTypeId == id).ToListAsync());
        _db.UserBuyers.RemoveRange(await _db.UserBuyers.Where(b => b.BuyerId == id).ToListAsync());
        _db.Attributes.Remove(a); _audit.Record("Attribute", id.ToString(), "Deleted attribute", "DELETE", $"{a.Type} {a.Code} {a.Name}");
        await _db.SaveChangesAsync(); this.Success("Deleted.");
        return RedirectToAction(nameof(Index), new { type = a.Type });
    }
}

// ---------------- GH-13 Teams ----------------
[RequirePermission(Permissions.UsersEdit)]
public class TeamsController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public TeamsController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    public async Task<IActionResult> Index()
    {
        ViewBag.Counts = await _db.Users.Where(u => u.TeamId != null).GroupBy(u => u.TeamId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return View(await _db.Teams.OrderBy(t => t.Name).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Rename(Guid id, string name)
    {
        name = (name ?? "").Trim();
        var t = await _db.Teams.FirstOrDefaultAsync(x => x.Id == id); if (t is null) return NotFound();
        if (name == "") { this.Fail("Team name is required."); return RedirectToAction(nameof(Index)); }
        if (await _db.Teams.AnyAsync(x => x.Name == name && x.Id != id)) { this.Fail($"Already exists: {name}"); return RedirectToAction(nameof(Index)); }
        var old = t.Name; t.Name = name;
        _audit.Record("Team", id.ToString(), "Team renamed", "UPDATE", $"{old} → {name}");
        await _db.SaveChangesAsync(); this.Success("Team renamed");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Delete(Guid id)
    {
        var t = await _db.Teams.FirstOrDefaultAsync(x => x.Id == id); if (t is null) return NotFound();
        if (await _db.Users.AnyAsync(u => u.TeamId == id)) { this.Fail("Team has employees — move them first"); return RedirectToAction(nameof(Index)); }
        if (await _db.TnaTemplateSteps.AnyAsync(s => s.TeamId == id) || await _db.TnaSteps.AnyAsync(s => s.ResponsibleTeamId == id))
        { this.Fail("Team is responsible for TnA steps — change those templates first"); return RedirectToAction(nameof(Index)); }
        _db.Teams.Remove(t); _audit.Record("Team", id.ToString(), "Team deleted", "DELETE", t.Name);
        await _db.SaveChangesAsync(); this.Success("Team deleted");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Save(string[] names)
    {
        var clean = names.Select(n => (n ?? "").Trim()).Where(n => n != "").ToList();
        var dup = clean.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) { this.Fail($"'{dup.Key}' is entered twice."); return RedirectToAction(nameof(Index)); }
        var existing = (await _db.Teams.Select(t => t.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = clean.Where(n => !existing.Contains(n)).ToList();
        foreach (var n in added) _db.Teams.Add(new Team { Name = n });
        if (added.Count > 0) _audit.Record("Team", null, "Created teams", "CREATE", string.Join(", ", added));
        await _db.SaveChangesAsync();
        if (clean.Count > added.Count) this.Fail($"Already exists: {string.Join(", ", clean.Where(existing.Contains))}. {added.Count} added.");   // US-022
        else this.Success("Teams added");
        return RedirectToAction(nameof(Index));
    }
}

// ---------------- GH-12 Employee list ----------------
public class EmployeesVm
{
    public string Tab { get; set; } = "Active";
    public PagedResult<AppUser> Page { get; set; } = new();
    public List<Team> Teams { get; set; } = new();
    public List<Role> Roles { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    public List<MasterAttribute> Buyers { get; set; } = new();
    public Guid? FactoryFilter, TeamFilter, RoleFilter;
    public bool RoleNotSet { get; set; }
    public string? Q { get; set; }
    public int ActiveCount { get; set; }
    public int ArchivedCount { get; set; }
    public AppUser? Editing { get; set; }
}

[RequirePermission(Permissions.UsersEdit)]
public class EmployeesController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public EmployeesController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    private IQueryable<AppUser> Filtered(UserStatus status, Guid? factory, Guid? team, string? role, string? q)
    {
        var u = _db.Users.Where(x => x.Status == status);
        if (factory != null) u = u.Where(x => x.Factories.Any(f => f.FactoryId == factory));
        if (team != null) u = u.Where(x => x.TeamId == team);
        if (role == "none") u = u.Where(x => x.RoleId == null); else if (Guid.TryParse(role, out var r)) u = u.Where(x => x.RoleId == r);
        if (!string.IsNullOrWhiteSpace(q)) u = u.Where(x => x.Username.Contains(q) || x.Name.Contains(q) || (x.EmpId != null && x.EmpId.Contains(q)) || (x.Email != null && x.Email.Contains(q)));
        return u;
    }

    public async Task<IActionResult> Index(string tab = "Active", Guid? factory = null, Guid? team = null, string? role = null, string? q = null, Guid? edit = null, bool create = false, int page = 1, int pageSize = 20)
    {
        var status = tab == "Archived" ? UserStatus.Archived : UserStatus.Active;
        var uq = Filtered(status, factory, team, role, q).Include(u => u.Team).Include(u => u.Role).Include(u => u.Factories).ThenInclude(f => f.Factory).Include(u => u.Buyers).ThenInclude(b => b.Buyer);
        var vm = new EmployeesVm
        {
            Tab = tab, FactoryFilter = factory, TeamFilter = team, RoleFilter = Guid.TryParse(role, out var rid) ? rid : null, RoleNotSet = role == "none", Q = q,
            ActiveCount = await _db.Users.CountAsync(u => u.Status == UserStatus.Active), ArchivedCount = await _db.Users.CountAsync(u => u.Status == UserStatus.Archived),
            Page = await uq.OrderBy(u => u.Name).AsSplitQuery().ToPagedAsync(page, pageSize),
            Teams = await _db.Teams.OrderBy(t => t.Name).ToListAsync(), Roles = await _db.Roles.OrderBy(r => r.Name).ToListAsync(),
            Factories = await _db.Factories.OrderBy(f => f.Name).ToListAsync(),
            Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).ToListAsync(),
        };
        if (edit != null) vm.Editing = await _db.Users.Include(u => u.Factories).Include(u => u.Buyers).FirstOrDefaultAsync(u => u.Id == edit);
        else if (create) vm.Editing = new AppUser();
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Save(Guid? id, string username, string name, string? empId, string? email, string? phone, Guid? teamId, Guid? roleId,
        Guid[]? factoryIds, Guid[]? buyerIds, string? password)
    {
        username = (username ?? "").Trim(); name = (name ?? "").Trim();
        if (username == "" || name == "") { this.Fail("Username and name are required."); return RedirectToAction(nameof(Index)); }
        if (await _db.Users.AnyAsync(u => u.Username == username && u.Id != id)) { this.Fail("Username already exists."); return RedirectToAction(nameof(Index), new { create = id is null, edit = id }); }
        empId = (empId ?? "").Trim(); email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        if (empId == "") { this.Fail("Emp ID is required."); return RedirectToAction(nameof(Index), new { create = id is null, edit = id }); }
        if (await _db.Users.AnyAsync(u => u.EmpId == empId && u.Id != id)) { this.Fail("Emp ID already exists."); return RedirectToAction(nameof(Index), new { create = id is null, edit = id }); }
        if (email != null && !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) { this.Fail("Email is not valid."); return RedirectToAction(nameof(Index), new { create = id is null, edit = id }); }

        AppUser? u;
        if (id is null)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < 8) { this.Fail("A new user needs a password of at least 8 characters."); return RedirectToAction(nameof(Index), new { create = true }); }
            u = new AppUser { Username = username }; _db.Users.Add(u);
            u.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>().HashPassword(u, password);
        }
        else
        {
            u = await _db.Users.Include(x => x.Factories).Include(x => x.Buyers).FirstOrDefaultAsync(x => x.Id == id);
            if (u is null) return NotFound();
            if (!string.IsNullOrWhiteSpace(password))
            {
                if (password.Length < 8) { this.Fail("Password must be at least 8 characters."); return RedirectToAction(nameof(Index), new { edit = id }); }
                u.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>().HashPassword(u, password);
                u.FailedLogins = 0; u.LockedUntil = null;
            }
        }
        u.Username = username; u.Name = name; u.EmpId = empId; u.Email = email; u.Phone = phone; u.TeamId = teamId; u.RoleId = roleId;
        // US-020: a user is active only with team and role set; not-yet-complete users stay in the Archived tab until finished
        u.Status = teamId != null && roleId != null ? UserStatus.Active : UserStatus.Archived;

        if (id != null)
        {
            _db.UserFactories.RemoveRange(u.Factories); _db.UserBuyers.RemoveRange(u.Buyers);
        }
        foreach (var f in factoryIds ?? Array.Empty<Guid>()) _db.UserFactories.Add(new UserFactory { User = u, FactoryId = f });
        foreach (var b in buyerIds ?? Array.Empty<Guid>()) _db.UserBuyers.Add(new UserBuyer { User = u, BuyerId = b });

        _audit.Record("User", u.Id.ToString(), id is null ? "Created user" : "Edited user", id is null ? "CREATE" : "UPDATE", $"{username} status {u.Status}");
        await _db.SaveChangesAsync();
        if (u.Status == UserStatus.Archived) this.Fail("Saved — set team and role to activate");
        else this.Success("Employee saved and active");
        return RedirectToAction(nameof(Index), new { tab = u.Status.ToString() });
    }

    /// <summary>"Export" on the Employee List (current tab and filters).</summary>
    public async Task<IActionResult> Export(string tab = "Active", Guid? factory = null, Guid? team = null, string? role = null, string? q = null)
    {
        var list = await Filtered(tab == "Archived" ? UserStatus.Archived : UserStatus.Active, factory, team, role, q).Include(u => u.Team).Include(u => u.Role)
            .Include(u => u.Factories).ThenInclude(f => f.Factory).Include(u => u.Buyers).ThenInclude(b => b.Buyer).OrderBy(u => u.Name).AsSplitQuery().ToListAsync();
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Employees");
        var head = new[] { "Username", "Name", "Emp ID", "Team", "Role", "Factories", "Buyers", "Email", "Phone", "Status" };
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Range(1, 1, 1, head.Length).Style.Font.Bold = true;
        for (var r = 0; r < list.Count; r++)
        {
            var u = list[r];
            object?[] v = { u.Username, u.Name, u.EmpId, u.Team?.Name, u.Role?.Name, string.Join(", ", u.Factories.Select(f => f.Factory?.Code)), u.Buyers.Count == 0 ? "All" : string.Join(", ", u.Buyers.Select(b => b.Buyer?.Name)), u.Email, u.Phone, u.Status.ToString() };
            for (var c = 0; c < v.Length; c++) ws.Cell(r + 2, c + 1).Value = v[c]?.ToString() ?? "";
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "employees.xlsx");
    }

    [HttpPost]
    public async Task<IActionResult> Archive(Guid id)
    {
        var u = await _db.Users.FirstOrDefaultAsync(x => x.Id == id); if (u is null) return NotFound();
        if (u.Id == Me.UserId) { this.Fail("You cannot archive yourself."); return RedirectToAction(nameof(Index)); }
        u.Status = UserStatus.Archived; _audit.Record("User", id.ToString(), "Archived user", "UPDATE", u.Username);
        await _db.SaveChangesAsync(); this.Success($"{u.Username} archived.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Restore(Guid id)
    {
        var u = await _db.Users.FirstOrDefaultAsync(x => x.Id == id); if (u is null) return NotFound();
        if (u.TeamId == null || u.RoleId == null) { this.Fail("Set a team and role before restoring this user."); return RedirectToAction(nameof(Index), new { tab = "Archived", edit = id }); }
        u.Status = UserStatus.Active; _audit.Record("User", id.ToString(), "Restored user", "UPDATE", u.Username);
        await _db.SaveChangesAsync(); this.Success($"{u.Username} restored.");
        return RedirectToAction(nameof(Index));
    }
}

// ---------------- GH-08 / GH-09 / GH-10 / GH-11 Config ----------------
public record SoftConstraint(string Constraint, int Priority);

public class ConfigVm
{
    public AccountConfig Account { get; set; } = new();
    public AutoplanConfig AutoPlan { get; set; } = new();
    public List<SoftConstraint> Soft { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    /// <summary>Working weekdays per factory, indexed by DayOfWeek (Sunday = 0).</summary>
    public Dictionary<Guid, bool[]> WorkingDays { get; set; } = new();
    public string Tab { get; set; } = "OTL";
}

[RequirePermission(Permissions.ConfigEdit)]
public class ConfigController : AppController
{
    // Coarse → fine. The OPL must be the same or a coarser level than the OTL: i.e. the OTL starts with the OPL (OR-R1).
    public static readonly string[] Levels = { "Buyer", "Buyer+Style", "Buyer+Style+Season", "Buyer+Style+PO", "Buyer+Style+PO+Color" };
    public const int ServerMaxOpls = 5, ServerMaxSeconds = 10;
    public static readonly string[] DefaultSoft = { "Delivery date", "Number of splits" };

    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public ConfigController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    public async Task<IActionResult> Index(string tab = "OTL")
    {
        var ap = await _db.AutoplanConfigs.FirstAsync();
        var soft = new List<SoftConstraint>();
        try { soft = System.Text.Json.JsonSerializer.Deserialize<List<SoftConstraint>>(ap.SoftConstraintsJson ?? "[]", new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); } catch { }
        foreach (var d in DefaultSoft.Where(d => soft.All(x => x.Constraint != d))) soft.Add(new SoftConstraint(d, 2));
        var factories = await _db.Factories.Include(f => f.Cluster).OrderBy(f => f.Name).ToListAsync();
        var ids = factories.Select(f => f.Id).ToList();
        var patterns = await _db.ShiftPatterns.Where(p => ids.Contains(p.FactoryId)).ToListAsync();
        return View(new ConfigVm { Account = await _db.AccountConfigs.FirstAsync(), AutoPlan = ap, Soft = soft, Factories = factories, Tab = tab,
            WorkingDays = factories.ToDictionary(f => f.Id, f => FactoriesController.WorkingDays(patterns.Where(p => p.FactoryId == f.Id))) });
    }

    /// <summary>"Efficiency &amp; working days": default efficiency, efficiency mode and working weekdays of every factory, saved together.
    /// Factories whose settings changed have their lines re-flowed.</summary>
    [HttpPost]
    public async Task<IActionResult> SaveFactories([FromServices] PlanningService plan, Guid[] ids)
    {
        var factories = await _db.Factories.Where(f => ids.Contains(f.Id)).ToListAsync();
        var patterns = await _db.ShiftPatterns.Where(p => ids.Contains(p.FactoryId)).ToListAsync();
        var changed = new List<Factory>();
        foreach (var f in factories)
        {
            string V(string k) => Request.Form[$"{k}_{f.Id}"].ToString();
            if (!decimal.TryParse(V("eff"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var eff) || eff < 1 || eff > 150)
            { this.Fail($"{f.Name}: default efficiency must be between 1 and 150%."); return RedirectToAction(nameof(Index)); }
            var mode = Enum.TryParse<EfficiencyMode>(V("mode"), out var m) ? m : f.EfficiencyMode;
            var want = Request.Form[$"wd_{f.Id}"].Select(x => int.TryParse(x, out var d) ? d : -1).Where(d => d is >= 0 and <= 6).ToHashSet();
            if (want.Count == 0) { this.Fail($"{f.Name}: choose at least one working day."); return RedirectToAction(nameof(Index)); }
            var mine = patterns.Where(p => p.FactoryId == f.Id).ToList();
            var have = FactoriesController.WorkingDays(mine);
            var daysChanged = Enumerable.Range(0, 7).Any(d => have[d] != want.Contains(d));
            if (!daysChanged && eff == f.DefaultEfficiency && mode == f.EfficiencyMode) continue;
            var before = new { f.DefaultEfficiency, f.EfficiencyMode, days = string.Join(",", Enumerable.Range(0, 7).Where(d => have[d])) };
            f.DefaultEfficiency = eff; f.EfficiencyMode = mode;
            if (daysChanged)
            {
                var typical = mine.Where(p => p.Hours > 0).Select(p => p.Hours).DefaultIfEmpty(await _db.Lines.Where(l => l.FactoryId == f.Id).Select(l => (decimal?)l.DefaultHours).MaxAsync() ?? 8m).Max();
                for (var d = 0; d < 7; d++)
                {
                    var row = mine.FirstOrDefault(p => (int)p.Weekday == d);
                    if (!want.Contains(d)) { if (row is null) _db.ShiftPatterns.Add(new ShiftPattern { FactoryId = f.Id, Weekday = (DayOfWeek)d, Hours = 0 }); else row.Hours = 0; }
                    else if (row is { Hours: <= 0 }) { if (d != 0) _db.ShiftPatterns.Remove(row); else row.Hours = typical; }   // Mon–Sat work by default; Sunday needs its hours
                    else if (row is null && d == 0) _db.ShiftPatterns.Add(new ShiftPattern { FactoryId = f.Id, Weekday = DayOfWeek.Sunday, Hours = typical });
                }
            }
            _audit.Record("Factory", f.Id.ToString(), "Changed efficiency & working days", "CAPACITY", $"{f.Code}: {mode}, default {eff}%, days {string.Join(",", want.OrderBy(d => d))}", null, before, new { eff, mode });
            changed.Add(f);
        }
        if (changed.Count == 0) { this.Success("Nothing changed."); return RedirectToAction(nameof(Index)); }
        await _db.SaveChangesAsync();
        try
        {
            var lineIds = await _db.Lines.Where(l => changed.Select(f => f.Id).Contains(l.FactoryId)).Select(l => l.Id).ToListAsync();
            await plan.ReflowLinesAsync(lineIds, "Efficiency & working days changed");
            this.Success($"Efficiency & working days saved · plan re-flowed ({changed.Count} factory(ies))");
        }
        catch (PlanException ex) { this.Fail($"Saved, but the plan could not re-flow: {ex.Message}"); }
        return RedirectToAction(nameof(Index));
    }

    // GH-08 efficiency mode and default efficiency per factory
    [HttpPost]
    public async Task<IActionResult> SaveFactory(Guid id, EfficiencyMode mode, decimal defaultEfficiency)
    {
        var f = await _db.Factories.FirstOrDefaultAsync(x => x.Id == id); if (f is null) return NotFound();
        if (defaultEfficiency < 1 || defaultEfficiency > 150) { this.Fail("Default efficiency must be between 1 and 150%."); return RedirectToAction(nameof(Index)); }
        var before = new { f.EfficiencyMode, f.DefaultEfficiency };
        f.EfficiencyMode = mode; f.DefaultEfficiency = defaultEfficiency;
        _audit.Record("Factory", f.Id.ToString(), "Changed efficiency settings", "CONFIG", $"{f.Code}: {mode}, default {defaultEfficiency}%", null, before, new { mode, defaultEfficiency });
        await _db.SaveChangesAsync(); this.Success($"{f.Name}: efficiency settings saved. Plans re-flow from tomorrow.");
        return RedirectToAction(nameof(Index));
    }

    // GH-09 benchmarking
    [HttpPost]
    public async Task<IActionResult> SaveBenchmarks(int tnaSlightMajorDays, int earlyOnTimeDays, decimal hlOverloadHours)
    {
        if (tnaSlightMajorDays < 0 || earlyOnTimeDays < 0 || hlOverloadHours < 0) { this.Fail("Values cannot be negative."); return RedirectToAction(nameof(Index)); }
        var c = await _db.AccountConfigs.FirstAsync();
        var before = new { c.TnaSlightMajorDays, c.EarlyOnTimeDays, c.HlOverloadHours };
        c.TnaSlightMajorDays = tnaSlightMajorDays; c.EarlyOnTimeDays = earlyOnTimeDays; c.HlOverloadHours = hlOverloadHours;
        _audit.Record("Config", c.Id.ToString(), "Changed benchmarking thresholds", "CONFIG", "Benchmarks updated", null, before, new { tnaSlightMajorDays, earlyOnTimeDays, hlOverloadHours });
        await _db.SaveChangesAsync(); this.Success("Benchmarking saved.");
        return RedirectToAction(nameof(Index));
    }

    // GH-10 account level: each tab saves its own setting
    [HttpPost]
    public async Task<IActionResult> SaveAccount(string tab, string? otlVariation, string? oplVariation, int? sewingEndBufferDays, string? dateFromPlanMode, string? tnaTargetMode, bool approvalsEnabled)
    {
        var c = await _db.AccountConfigs.FirstAsync();
        var before = new { c.OtlVariation, c.OplVariation, c.SewingEndBufferDays, c.DateFromPlanMode, c.TnaTargetMode, c.ApprovalsEnabled };
        switch (tab)
        {
            case "OTL":
                if (otlVariation is null || oplVariation is null || !Levels.Contains(otlVariation) || !Levels.Contains(oplVariation)) { this.Fail("Choose valid OTL and OPL levels."); return RedirectToAction(nameof(Index), new { tab }); }
                if (!otlVariation.StartsWith(oplVariation)) { this.Fail("OPL must be the same level as OTL or coarser."); return RedirectToAction(nameof(Index), new { tab }); }
                c.OtlVariation = otlVariation; c.OplVariation = oplVariation; break;
            case "SEWING":
                if (sewingEndBufferDays is null or < 0 or > 365) { this.Fail("Enter a number of days between 0 and 365."); return RedirectToAction(nameof(Index), new { tab }); }
                c.SewingEndBufferDays = sewingEndBufferDays.Value; break;
            case "PLAN":
                if (dateFromPlanMode is not ("Automatic" or "Manual")) { this.Fail("Choose a method."); return RedirectToAction(nameof(Index), new { tab }); }
                c.DateFromPlanMode = dateFromPlanMode; break;
            case "TNA":
                if (tnaTargetMode is not ("FirstStep" or "PCD" or "Manual")) { this.Fail("Choose a method."); return RedirectToAction(nameof(Index), new { tab }); }
                c.TnaTargetMode = tnaTargetMode; break;
            case "APPROVALS": c.ApprovalsEnabled = approvalsEnabled; break;
            default: return BadRequest();
        }
        _audit.Record("Config", c.Id.ToString(), "Changed account configuration", "CONFIG", $"Account rule '{tab}' updated", null, before,
            new { c.OtlVariation, c.OplVariation, c.SewingEndBufferDays, c.DateFromPlanMode, c.TnaTargetMode, c.ApprovalsEnabled });
        await _db.SaveChangesAsync(); this.Success("Configuration saved.");
        return RedirectToAction(nameof(Index), new { tab });
    }

    // GH-11 Auto Plan: soft constraint priorities and run limits (capped by the server maximum)
    [HttpPost]
    public async Task<IActionResult> SaveAutoPlan(string[] constraint, int[] priority, int maxOplsPerRun, int solverSecondsPerOpl)
    {
        if (constraint.Length != priority.Length || priority.Any(p => p is < 1 or > 3)) { this.Fail("Priorities are High (3), Medium (2) or Low (1)."); return RedirectToAction(nameof(Index), new { tab = "AUTOPLAN" }); }
        var ap = await _db.AutoplanConfigs.FirstAsync();
        ap.SoftConstraintsJson = System.Text.Json.JsonSerializer.Serialize(constraint.Zip(priority, (c, p) => new SoftConstraint(c, p)));
        ap.MaxOplsPerRun = Math.Clamp(maxOplsPerRun, 1, ServerMaxOpls); ap.SolverSecondsPerOpl = Math.Clamp(solverSecondsPerOpl, 1, ServerMaxSeconds);
        _audit.Record("Config", ap.Id.ToString(), "Changed Auto Plan settings", "CONFIG", $"max OPLs {ap.MaxOplsPerRun}, {ap.SolverSecondsPerOpl}s per OPL");
        await _db.SaveChangesAsync(); this.Success("Auto Plan settings saved.");
        return RedirectToAction(nameof(Index), new { tab = "AUTOPLAN" });
    }
}

// ---------------- GH-15 Learning curves ----------------
public class LearningCurvesController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public LearningCurvesController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    public async Task<IActionResult> Index()
    {
        var curves = await _db.LearningCurves.Include(c => c.Days).OrderBy(c => c.Name).ToListAsync();
        var opl = await _db.Opls.Where(o => o.LearningCurveId != null).GroupBy(o => o.LearningCurveId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var strip = await _db.Strips.Where(o => o.LearningCurveId != null).GroupBy(o => o.LearningCurveId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        ViewBag.Usage = curves.ToDictionary(c => c.Id, c => (Opls: opl.GetValueOrDefault(c.Id), Strips: strip.GetValueOrDefault(c.Id)));
        return View(curves);
    }

    /// <summary>Save one row of the grid. Empty trailing days are dropped; values are 1–150%. A dip on a later day is allowed (the page warns).</summary>
    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> Save(Guid? id, string name, string?[] efficiencies)
    {
        name = (name ?? "").Trim();
        if (name == "") { this.Fail("Curve name is required."); return RedirectToAction(nameof(Index)); }
        var raw = efficiencies.Select(x => (x ?? "").Trim()).ToList();
        while (raw.Count > 0 && raw[^1] == "") raw.RemoveAt(raw.Count - 1);
        if (raw.Count == 0) { this.Fail("A curve needs at least Day 1."); return RedirectToAction(nameof(Index)); }   // US-018
        var days = new List<decimal>();
        foreach (var (v, i) in raw.Select((v, i) => (v, i)))
        {
            if (!decimal.TryParse(v, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d)) { this.Fail($"Day {i + 1}: enter a value (gaps are not allowed)."); return RedirectToAction(nameof(Index)); }
            if (d < 1 || d > 150) { this.Fail("Efficiency values must be between 1 and 150%."); return RedirectToAction(nameof(Index)); }
            days.Add(d);
        }
        if (await _db.LearningCurves.AnyAsync(c => c.Name == name && c.Id != id)) { this.Fail("A curve with that name exists."); return RedirectToAction(nameof(Index)); }

        var curve = id is null ? new LearningCurve() : await _db.LearningCurves.Include(c => c.Days).FirstOrDefaultAsync(c => c.Id == id);
        if (curve is null) return NotFound();
        curve.Name = name;
        if (id is null) _db.LearningCurves.Add(curve); else _db.LearningCurveDays.RemoveRange(curve.Days);
        for (var i = 0; i < days.Count; i++) _db.LearningCurveDays.Add(new LearningCurveDay { LearningCurveId = curve.Id, DayNo = i + 1, EfficiencyPct = days[i] });
        _audit.Record("LearningCurve", curve.Id.ToString(), id is null ? "Created learning curve" : "Edited learning curve", id is null ? "CREATE" : "UPDATE", $"{name}: {string.Join(", ", days)}");
        await _db.SaveChangesAsync(); this.Success("Learning curve saved.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<string> FreeNameAsync(string stem)
    {
        var names = (await _db.LearningCurves.Select(c => c.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(stem)) return stem;
        for (var i = 2; ; i++) if (!names.Contains($"{stem} {i}")) return $"{stem} {i}";
    }

    /// <summary>"+ Add Row": a new curve 50 / 75 / 100 % to edit in place.</summary>
    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> AddRow()
    {
        var c = new LearningCurve { Name = await FreeNameAsync($"New curve {await _db.LearningCurves.CountAsync() + 1}") };
        _db.LearningCurves.Add(c);
        foreach (var (v, i) in new[] { 50m, 75m, 100m }.Select((v, i) => (v, i))) _db.LearningCurveDays.Add(new LearningCurveDay { LearningCurveId = c.Id, DayNo = i + 1, EfficiencyPct = v });
        _audit.Record("LearningCurve", c.Id.ToString(), "Created learning curve", "CREATE", c.Name);
        await _db.SaveChangesAsync(); this.Success("Curve added");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> Copy(Guid id)
    {
        var src = await _db.LearningCurves.Include(c => c.Days).FirstOrDefaultAsync(c => c.Id == id); if (src is null) return NotFound();
        var c = new LearningCurve { Name = await FreeNameAsync($"Copy of {src.Name}") };
        _db.LearningCurves.Add(c);
        foreach (var d in src.Days) _db.LearningCurveDays.Add(new LearningCurveDay { LearningCurveId = c.Id, DayNo = d.DayNo, EfficiencyPct = d.EfficiencyPct });
        _audit.Record("LearningCurve", c.Id.ToString(), "Copied learning curve", "CREATE", $"{src.Name} → {c.Name}");
        await _db.SaveChangesAsync(); this.Success("Curve copied");
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Export()
    {
        var curves = await _db.LearningCurves.Include(c => c.Days).OrderBy(c => c.Name).ToListAsync();
        var n = Math.Max(1, curves.Select(c => c.Days.Count).DefaultIfEmpty(0).Max());
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Learning curves");
        ws.Cell(1, 1).Value = "Name"; for (var i = 0; i < n; i++) ws.Cell(1, i + 2).Value = $"Day {i + 1}";
        ws.Range(1, 1, 1, n + 1).Style.Font.Bold = true;
        for (var r = 0; r < curves.Count; r++)
        {
            ws.Cell(r + 2, 1).Value = curves[r].Name;
            foreach (var d in curves[r].Days) ws.Cell(r + 2, d.DayNo + 1).Value = d.EfficiencyPct;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "learning-curves.xlsx");
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var c = await _db.LearningCurves.FirstOrDefaultAsync(x => x.Id == id); if (c is null) return NotFound();
        if (await _db.Opls.AnyAsync(o => o.LearningCurveId == id) || await _db.Strips.AnyAsync(o => o.LearningCurveId == id)) { this.Fail("This curve is applied to an OPL and cannot be deleted."); return RedirectToAction(nameof(Index)); }
        _db.LearningCurves.Remove(c); _audit.Record("LearningCurve", id.ToString(), "Deleted learning curve", "DELETE", c.Name);
        await _db.SaveChangesAsync(); this.Success("Deleted.");
        return RedirectToAction(nameof(Index));
    }
}
