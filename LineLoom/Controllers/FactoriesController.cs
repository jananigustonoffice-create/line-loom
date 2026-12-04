using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class FactoryListVm
{
    public int[] Totals { get; set; } = new int[4];   // factories, lines, operators, product types
    public Dictionary<Guid, int> Operators { get; set; } = new();
    public Dictionary<Guid, Dictionary<string, string>> Uom { get; set; } = new();
    public PagedResult<Factory> Page { get; set; } = new();
    public Dictionary<Guid, List<string>> ProductTypes { get; set; } = new();
    public Dictionary<Guid, List<Guid>> ProductTypeIds { get; set; } = new();
    public Dictionary<Guid, HashSet<Guid>> InUse { get; set; } = new();
    public List<MasterAttribute> AllProductTypes { get; set; } = new();
    public List<Cluster> Clusters { get; set; } = new();
    public string? Q { get; set; }
    public Guid? Cluster { get; set; }
    public Guid? Open { get; set; }
}

public record FactoryLineRow(Line Line, string Floor, string Section, int Strips);
public class FactoryDetailVm
{
    public Factory Factory { get; set; } = new();
    public List<FactoryLineRow> Lines { get; set; } = new();
    public List<Holiday> Upcoming { get; set; } = new();
    public string WorkingDays { get; set; } = "";
    public string? SewingUom { get; set; }
    public List<string> Floors { get; set; } = new();
    public bool CanEdit { get; set; }
}

public class FactoryEditVm
{
    public Factory Factory { get; set; } = new();
    public List<Cluster> Clusters { get; set; } = new();
    public List<Line> Lines { get; set; } = new();
    public List<Holiday> Holidays { get; set; } = new();
    public decimal[] ShiftHours { get; set; } = new decimal[7];   // index = DayOfWeek
    public List<MasterAttribute> ProductTypes { get; set; } = new();
    public HashSet<Guid> Allocated { get; set; } = new();
}

public class FactoriesController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    private readonly PlanningService _plan;
    public FactoriesController(LineLoomDbContext db, AuditService audit, PlanningService plan) { _db = db; _audit = audit; _plan = plan; }

    // View access for everyone signed in; edits need masters.edit. Index is read-only so it's exempt below.
    [HttpGet]
    private IQueryable<Factory> Filtered(string? q, Guid? cluster)
    {
        var f = ScopedFactories(_db);
        if (!string.IsNullOrWhiteSpace(q)) f = f.Where(x => x.Name.Contains(q) || x.Code.Contains(q) || (x.Location != null && x.Location.Contains(q)));
        if (cluster != null) f = f.Where(x => x.ClusterId == cluster);
        return f;
    }

    public async Task<IActionResult> Index(string? q, Guid? cluster, Guid? open, int page = 1, int pageSize = 20)
    {
        var fq = Filtered(q, cluster).Include(f => f.Cluster).Include(f => f.Lines).OrderBy(f => f.Name);
        var paged = await fq.ToPagedAsync(page, pageSize);
        var ids = paged.Items.Select(f => f.Id).ToList();
        var types = await _db.FactoryProductTypes.Where(x => ids.Contains(x.FactoryId)).Include(x => x.ProductType).ToListAsync();
        var inUse = await _db.Opls.Where(o => ids.Contains(o.OrderSplit!.FactoryId)).Select(o => new { o.OrderSplit!.FactoryId, o.ProductTypeId }).Distinct().ToListAsync();
        return View(new FactoryListVm
        {
            Page = paged, Q = q, Cluster = cluster, Open = open,
            Clusters = await _db.Clusters.OrderBy(c => c.Name).ToListAsync(),
            ProductTypeIds = types.GroupBy(t => t.FactoryId).ToDictionary(g => g.Key, g => g.Select(x => x.ProductTypeId).ToList()),
            InUse = inUse.GroupBy(x => x.FactoryId).ToDictionary(g => g.Key, g => g.Select(x => x.ProductTypeId).ToHashSet()),
            ProductTypes = types.GroupBy(t => t.FactoryId).ToDictionary(g => g.Key, g => g.Select(x => x.ProductType!.Name).OrderBy(n => n).ToList()),
            AllProductTypes = await _db.Attributes.Where(a => a.Type == "PRODUCT_TYPE").OrderBy(a => a.Name).ToListAsync(),
            Totals = await TotalsAsync(),
            Operators = (await _db.Lines.Where(l => ids.Contains(l.FactoryId) && l.IsActive).GroupBy(l => l.FactoryId).Select(g => new { g.Key, N = g.Sum(x => x.DefaultOperators) }).ToListAsync()).ToDictionary(x => x.Key, x => x.N),
            Uom = (await _db.UomMappings.Where(u => ids.Contains(u.FactoryId)).ToListAsync()).GroupBy(u => u.FactoryId).ToDictionary(g => g.Key, g => g.ToDictionary(u => u.Department, u => u.Uom)),
        });
    }

    private async Task<int[]> TotalsAsync()
    {
        var fIds = await ScopedFactories(_db).Select(f => f.Id).ToListAsync();
        var lines = _db.Lines.Where(l => fIds.Contains(l.FactoryId) && l.IsActive);
        return new[] { fIds.Count, await lines.CountAsync(), await lines.SumAsync(l => (int?)l.DefaultOperators) ?? 0, await _db.FactoryProductTypes.Where(x => fIds.Contains(x.FactoryId)).Select(x => x.ProductTypeId).Distinct().CountAsync() };
    }

    [HttpGet, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> Edit(Guid? id)
    {
        var vm = new FactoryEditVm
        {
            Clusters = await _db.Clusters.OrderBy(c => c.Name).ToListAsync(),
            ProductTypes = await _db.Attributes.Where(a => a.Type == "PRODUCT_TYPE").OrderBy(a => a.Name).ToListAsync(),
        };
        if (id is null) return View(vm);
        var f = await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == id);
        if (f is null) return NotFound();
        vm.Factory = f;
        vm.Lines = await _db.Lines.Where(l => l.FactoryId == f.Id).OrderBy(l => l.Code).ToListAsync();
        vm.Holidays = await _db.Holidays.Where(h => h.FactoryId == f.Id).OrderBy(h => h.Date).ToListAsync();
        foreach (var s in await _db.ShiftPatterns.Where(s => s.FactoryId == f.Id).ToListAsync()) vm.ShiftHours[(int)s.Weekday] = s.Hours;
        vm.Allocated = (await _db.FactoryProductTypes.Where(x => x.FactoryId == f.Id).Select(x => x.ProductTypeId).ToListAsync()).ToHashSet();
        return View(vm);
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> Save(Guid? id, string code, string name, Guid? clusterId, string? location, string timeZone,
        EfficiencyMode efficiencyMode, decimal defaultEfficiency, int operatorCount, Guid[]? productTypeIds)
    {
        code = (code ?? "").Trim(); name = (name ?? "").Trim();
        if (code == "" || name == "") { this.Fail("Code and name are required."); return RedirectToAction(nameof(Edit), new { id }); }
        if (defaultEfficiency is < 1 or > 150) { this.Fail("Default efficiency must be between 1 and 150%."); return RedirectToAction(nameof(Edit), new { id }); }
        if (await _db.Factories.AnyAsync(f => f.Code == code && f.Id != id)) { this.Fail($"Factory code '{code}' is already used."); return RedirectToAction(nameof(Edit), new { id }); }   // US-010
        try { TimeZoneInfo.FindSystemTimeZoneById(timeZone); } catch { this.Fail($"Unknown time zone '{timeZone}'."); return RedirectToAction(nameof(Edit), new { id }); }

        var f = id is null ? new Factory() : await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == id);
        if (f is null) return NotFound();
        var isNew = id is null;
        f.Code = code; f.Name = name; f.ClusterId = clusterId; f.Location = location; f.TimeZone = timeZone;
        f.EfficiencyMode = efficiencyMode; f.DefaultEfficiency = defaultEfficiency; f.OperatorCount = operatorCount;
        if (isNew) _db.Factories.Add(f);

        if (productTypeIds is not null || !isNew)
        {
            var want = (productTypeIds ?? Array.Empty<Guid>()).ToHashSet();
            var have = isNew ? new List<FactoryProductType>() : await _db.FactoryProductTypes.Where(x => x.FactoryId == f.Id).ToListAsync();
            _db.FactoryProductTypes.RemoveRange(have.Where(h => !want.Contains(h.ProductTypeId)));
            foreach (var pt in want.Where(w => have.All(h => h.ProductTypeId != w))) _db.FactoryProductTypes.Add(new FactoryProductType { Factory = f, ProductTypeId = pt });
        }
        _audit.Record("Factory", f.Id.ToString(), isNew ? "Created factory" : "Updated factory", isNew ? "CREATE" : "UPDATE", $"{f.Code} {f.Name}");
        await _db.SaveChangesAsync();
        this.Success("Factory saved.");
        return RedirectToAction(nameof(Edit), new { id = f.Id });
    }

    /// <summary>Bulk Allocate / Remove product types for the ticked factories.</summary>
    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> BulkAllocate(Guid[] factoryIds, Guid[] productTypeIds, string mode = "add")
    {
        if (factoryIds.Length == 0 || productTypeIds.Length == 0) { this.Fail("Tick at least one factory and one product type."); return RedirectToAction(nameof(Index)); }
        var factories = await ScopedFactories(_db).Where(f => factoryIds.Contains(f.Id)).ToListAsync();
        var existing = await _db.FactoryProductTypes.Where(x => factoryIds.Contains(x.FactoryId)).ToListAsync();
        if (mode == "remove")
        {
            var gone = existing.Where(e => productTypeIds.Contains(e.ProductTypeId)).ToList();
            _db.FactoryProductTypes.RemoveRange(gone);
            _audit.Record("Factory", null, "Bulk removed product types", "UPDATE", $"{productTypeIds.Length} product type(s) from {factories.Count} factories");
            await _db.SaveChangesAsync(); this.Success($"Product types removed ({gone.Count} allocation(s)).");
            return RedirectToAction(nameof(Index));
        }
        foreach (var f in factories) foreach (var pt in productTypeIds)
            if (!existing.Any(e => e.FactoryId == f.Id && e.ProductTypeId == pt)) _db.FactoryProductTypes.Add(new FactoryProductType { FactoryId = f.Id, ProductTypeId = pt });
        _audit.Record("Factory", null, "Bulk allocated product types", "UPDATE", $"{productTypeIds.Length} product type(s) → {factories.Count} factories");
        await _db.SaveChangesAsync();
        this.Success($"Allocated {productTypeIds.Length} product type(s) to {factories.Count} factory(ies).");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>"Edit product types" for one factory. Orders already allocated keep their allocation.</summary>
    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> SaveProductTypes(Guid factoryId, Guid[]? productTypeIds, string? returnUrl)
    {
        var f = await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == factoryId); if (f is null) return NotFound();
        var want = (productTypeIds ?? Array.Empty<Guid>()).ToHashSet();
        var have = await _db.FactoryProductTypes.Where(x => x.FactoryId == factoryId).ToListAsync();
        _db.FactoryProductTypes.RemoveRange(have.Where(h => !want.Contains(h.ProductTypeId)));
        foreach (var pt in want.Where(w => have.All(h => h.ProductTypeId != w))) _db.FactoryProductTypes.Add(new FactoryProductType { FactoryId = factoryId, ProductTypeId = pt });
        _audit.Record("Factory", factoryId.ToString(), "Changed allocated product types", "UPDATE", $"{f.Code}: {want.Count} product type(s)");
        await _db.SaveChangesAsync(); this.Success("Product types saved");
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index));
    }

    /// <summary>"Export" on the Factories list (same filters).</summary>
    public async Task<IActionResult> Export(string? q, Guid? cluster)
    {
        var list = await Filtered(q, cluster).Include(f => f.Cluster).Include(f => f.Lines).Include(f => f.ProductTypes).ThenInclude(p => p.ProductType).OrderBy(f => f.Name).AsSplitQuery().ToListAsync();
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Factories");
        var head = new[] { "Cluster", "Factory", "Code", "Operator count", "#Sewing lines", "Location", "Default efficiency %", "Allocated product types" };
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Range(1, 1, 1, head.Length).Style.Font.Bold = true;
        var r = 2;
        foreach (var f in list)
        {
            var lines = f.Lines.Where(l => l.IsActive).ToList();
            ws.Cell(r, 1).Value = f.Cluster?.Name ?? ""; ws.Cell(r, 2).Value = f.Name; ws.Cell(r, 3).Value = f.Code; ws.Cell(r, 4).Value = lines.Sum(l => l.DefaultOperators);
            ws.Cell(r, 5).Value = lines.Count; ws.Cell(r, 6).Value = f.Location ?? ""; ws.Cell(r, 7).Value = f.DefaultEfficiency;
            ws.Cell(r, 8).Value = string.Join(", ", f.ProductTypes.Select(p => p.ProductType?.Name).OrderBy(n => n)); r++;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "factories.xlsx");
    }

    private static string FloorOf(Line l) { for (var n = l.OrgNode; n != null; n = n.Parent) if (n.Level == OrgLevel.Floor) return n.Name; return "Ground Floor"; }
    private static string SectionOf(Line l) => l.OrgNode is { } n && n.Level != OrgLevel.Floor && n.Level != OrgLevel.Plant ? n.Name : "Section 1";

    /// <summary>Working weekdays of a factory from its weekly shift pattern (no row = Monday–Saturday).</summary>
    public static bool[] WorkingDays(IEnumerable<ShiftPattern> pattern)
    {
        var w = new bool[7];
        for (var d = 0; d < 7; d++) { var row = pattern.FirstOrDefault(p => (int)p.Weekday == d); w[d] = row != null ? row.Hours > 0 : d != 0; }
        return w;
    }

    /// <summary>"View details &amp; lines" dialog body.</summary>
    public async Task<IActionResult> Detail(Guid id)
    {
        var f = await ScopedFactories(_db).Include(x => x.Cluster).FirstOrDefaultAsync(x => x.Id == id); if (f is null) return NotFound();
        var lines = await _db.Lines.Include(l => l.OrgNode).ThenInclude(n => n!.Parent).ThenInclude(n => n!.Parent).Where(l => l.FactoryId == id && l.IsActive).OrderBy(l => l.Code).ToListAsync();
        var strips = await _db.Strips.Where(s => s.Line!.FactoryId == id).GroupBy(s => s.LineId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var wd = WorkingDays(await _db.ShiftPatterns.Where(p => p.FactoryId == id).ToListAsync());
        var names = new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
        return PartialView("_Detail", new FactoryDetailVm
        {
            Factory = f, CanEdit = Me.Has("*") || Me.Has(Permissions.MastersEdit),
            Lines = lines.Select(l => new FactoryLineRow(l, FloorOf(l), SectionOf(l), strips.GetValueOrDefault(l.Id))).ToList(),
            Upcoming = await _db.Holidays.Where(h => h.FactoryId == id && h.Date >= Today).OrderBy(h => h.Date).Take(3).ToListAsync(),
            WorkingDays = string.Join(", ", Enumerable.Range(0, 7).Where(i => wd[(i + 1) % 7]).Select(i => names[i])),
            SewingUom = await _db.UomMappings.Where(u => u.FactoryId == id && u.Department == "Sewing").Select(u => u.Uom).FirstOrDefaultAsync(),
            Floors = (await _db.OrgNodes.Where(n => n.Level == OrgLevel.Floor).Select(n => n.Name).Distinct().ToListAsync()).OrderBy(n => n).ToList(),
        });
    }

    /// <summary>The org node a line hangs under: Floor › Section of the factory (created when new).</summary>
    private async Task<OrgNode> SectionNodeAsync(Guid factoryId, string floor, string section)
    {
        var nodes = await _db.OrgNodes.Where(n => n.FactoryId == factoryId).ToListAsync();
        var plant = nodes.FirstOrDefault(n => n.Level == OrgLevel.Plant);
        var fl = nodes.FirstOrDefault(n => n.Level == OrgLevel.Floor && n.Name == floor);
        if (fl is null) { fl = new OrgNode { FactoryId = factoryId, ParentId = plant?.Id, Level = OrgLevel.Floor, Name = floor }; _db.OrgNodes.Add(fl); }
        var sec = nodes.FirstOrDefault(n => n.Level == OrgLevel.Section && n.Name == section && n.ParentId == fl.Id);
        if (sec is null) { sec = new OrgNode { FactoryId = factoryId, ParentId = fl.Id, Level = OrgLevel.Section, Name = section }; _db.OrgNodes.Add(sec); }
        return sec;
    }

    /// <summary>Add / edit a sewing line (code unique in the factory). Changing operators or hours re-flows the line's strips.</summary>
    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> SaveLine(Guid factoryId, Guid? id, string code, string name, string? floor, string? section, int operators, decimal hours, string? returnUrl)
    {
        IActionResult Back() => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index), new { open = factoryId });
        var f = await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == factoryId); if (f is null) return NotFound();
        code = (code ?? "").Trim().ToUpperInvariant(); name = (name ?? "").Trim();
        if (code == "" || name == "") { this.Fail("Line name and code are required."); return Back(); }
        if (operators < 1) { this.Fail("Operators must be at least 1."); return Back(); }
        if (hours <= 0 || hours > 24) { this.Fail("Working hours / day must be between 0 and 24."); return Back(); }
        if (await _db.Lines.AnyAsync(l => l.FactoryId == factoryId && l.Code == code && l.Id != id)) { this.Fail("This code is already used in this factory."); return Back(); }
        var line = id is null ? new Line { FactoryId = factoryId } : await _db.Lines.FirstOrDefaultAsync(l => l.Id == id && l.FactoryId == factoryId);
        if (line is null) return NotFound();
        var capacityChanged = id != null && (line.DefaultOperators != operators || line.DefaultHours != hours);
        line.Code = code; line.Name = name; line.DefaultOperators = operators; line.DefaultHours = hours;
        line.OrgNodeId = (await SectionNodeAsync(factoryId, string.IsNullOrWhiteSpace(floor) ? "Ground Floor" : floor.Trim(), string.IsNullOrWhiteSpace(section) ? "Section 1" : section.Trim())).Id;
        if (id is null) _db.Lines.Add(line); else line.Version++;
        _audit.Record("Line", line.Id.ToString(), id is null ? "Line added" : "Line updated", id is null ? "CREATE" : "CAPACITY", $"{f.Code}/{code} · {operators} ops · {hours:0.#} h");
        await _db.SaveChangesAsync();
        if (capacityChanged)
        {
            try { await _plan.ReflowLinesAsync(new[] { line.Id }, $"{name}: defaults changed"); this.Success("Line saved · plan re-flowed"); }
            catch (PlanException ex) { this.Fail($"Line saved, but the plan could not re-flow: {ex.Message}"); }
        }
        else this.Success(id is null ? "Line added" : "Line saved");
        return Back();
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> AddLine(Guid factoryId, string code, string name, int operators, decimal hours)
    {
        var f = await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == factoryId); if (f is null) return NotFound();
        code = (code ?? "").Trim();
        if (code == "") this.Fail("Line code is required.");
        else if (await _db.Lines.AnyAsync(l => l.FactoryId == factoryId && l.Code == code)) this.Fail($"Line '{code}' already exists in this factory.");
        else
        {
            _db.Lines.Add(new Line { FactoryId = factoryId, Code = code, Name = string.IsNullOrWhiteSpace(name) ? code : name.Trim(), DefaultOperators = operators, DefaultHours = hours });
            _audit.Record("Line", null, "Added line", "CREATE", $"{f.Code}/{code}");
            await _db.SaveChangesAsync(); this.Success("Line added.");
        }
        return RedirectToAction(nameof(Edit), new { id = factoryId });
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> DeleteLine(Guid id, string? returnUrl)
    {
        var l = await _db.Lines.Include(x => x.Factory).FirstOrDefaultAsync(x => x.Id == id); if (l is null) return NotFound();
        IActionResult Back() => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Edit), new { id = l.FactoryId });
        if (await _db.Strips.AnyAsync(s => s.LineId == id)) { this.Fail("The line has planned strips — move or unload them first"); return Back(); }
        _db.LineCalendars.RemoveRange(await _db.LineCalendars.Where(c => c.LineId == id).ToListAsync());
        _db.Lines.Remove(l); _audit.Record("Line", id.ToString(), "Deleted line", "DELETE", $"{l.Factory?.Code}/{l.Code}");
        await _db.SaveChangesAsync(); this.Success("Line deleted");
        return Back();
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> SaveShift(Guid factoryId, decimal[] hours)
    {
        if (hours.Length != 7 || hours.Any(h => h < 0 || h > 24)) { this.Fail("Enter 7 values between 0 and 24 hours."); return RedirectToAction(nameof(Edit), new { id = factoryId }); }
        var existing = await _db.ShiftPatterns.Where(s => s.FactoryId == factoryId).ToListAsync();
        for (var d = 0; d < 7; d++)
        {
            var wd = (d + 1) % 7;   // form order is Mon..Sun; DayOfWeek is Sun=0
            var row = existing.FirstOrDefault(e => (int)e.Weekday == wd);
            if (row is null) _db.ShiftPatterns.Add(new ShiftPattern { FactoryId = factoryId, Weekday = (DayOfWeek)wd, Hours = hours[d] }); else row.Hours = hours[d];
        }
        _audit.Record("ShiftPattern", factoryId.ToString(), "Changed weekly shift hours", "UPDATE", string.Join("/", hours));
        await _db.SaveChangesAsync(); this.Success("Weekly shift hours saved.");
        return RedirectToAction(nameof(Edit), new { id = factoryId });
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> AddHoliday(Guid factoryId, DateOnly date, string name)
    {
        if (await _db.Holidays.AnyAsync(h => h.FactoryId == factoryId && h.Date == date)) this.Fail("A holiday already exists on that date.");
        else if (string.IsNullOrWhiteSpace(name)) this.Fail("Holiday name is required.");
        else
        {
            _db.Holidays.Add(new Holiday { FactoryId = factoryId, Date = date, Name = name.Trim() });
            _audit.Record("Holiday", factoryId.ToString(), "Added holiday", "CREATE", $"{date:dd-MM-yyyy} {name}");
            await _db.SaveChangesAsync(); this.Success("Holiday added.");
        }
        return RedirectToAction(nameof(Edit), new { id = factoryId });
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> DeleteHoliday(Guid id)
    {
        var h = await _db.Holidays.FirstOrDefaultAsync(x => x.Id == id); if (h is null) return NotFound();
        _db.Holidays.Remove(h); _audit.Record("Holiday", id.ToString(), "Deleted holiday", "DELETE", $"{h.Date:dd-MM-yyyy} {h.Name}");
        await _db.SaveChangesAsync(); this.Success("Holiday deleted.");
        return RedirectToAction(nameof(Edit), new { id = h.FactoryId });
    }

    // ---------------------------------------------------------------- GH-04 Shift setup
    public static readonly string[] Departments = { "Cutting", "Sewing", "Washing", "Finishing", "Packing" };
    public static readonly string[] UomOptions = { "Pieces", "Sets", "Dozens", "Minutes" };

    public async Task<IActionResult> Shift(Guid id, Guid? lineId, DateOnly? month)
    {
        var f = await ScopedFactories(_db).Include(x => x.Cluster).FirstOrDefaultAsync(x => x.Id == id); if (f is null) return NotFound();
        var lines = await _db.Lines.Include(l => l.OrgNode).ThenInclude(n => n!.Parent).Where(l => l.FactoryId == id && l.IsActive).OrderBy(l => l.Code).ToListAsync();
        var line = lines.FirstOrDefault(l => l.Id == lineId) ?? lines.FirstOrDefault();
        var m = month ?? new DateOnly(Today.Year, Today.Month, 1);
        var first = new DateOnly(m.Year, m.Month, 1);
        var start = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        var cal = line is null ? new List<PlanningService.CalendarDay>() : await _plan.GetCalendarAsync(line.Id, start, start.AddDays(41));
        var holidays = await _db.Holidays.Where(h => h.FactoryId == id).OrderBy(h => h.Date).ToListAsync();
        return View(new ShiftVm { Factory = f, Lines = lines, Line = line, Month = first, Calendar = cal, Holidays = holidays,
            AllFactories = await ScopedFactories(_db).OrderBy(x => x.Name).ToListAsync() });
    }

    /// <summary>Edit working hours / workforce for a date range on one or more lines of the factory; reset = back to the defaults.</summary>
    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> SaveLineCalendar(Guid factoryId, Guid lineId, Guid[]? lineIds, DateOnly from, DateOnly to, decimal? hours, int? operators, int? helpers, bool includeNonWorking, bool reset = false, string? month = null)
    {
        var ids = (lineIds is { Length: > 0 } ? lineIds : new[] { lineId }).Distinct().ToList();
        if (to < from) { this.Fail("To must be on or after From."); return RedirectToAction(nameof(Shift), new { id = factoryId, lineId, month }); }
        if (!reset && hours is null && operators is null && helpers is null) { this.Fail("Enter working hours, operators or helpers."); return RedirectToAction(nameof(Shift), new { id = factoryId, lineId, month }); }
        try
        {
            var edit = reset ? new PlanningService.CalendarEdit(null, null, null, null, null, null, true, true, false, false, true)
                : new PlanningService.CalendarEdit(hours, operators, null, null, helpers, null, includeNonWorking, includeNonWorking, false, false, false);
            foreach (var l in ids) await _plan.PutCalendarAsync(l, from, to, edit, null);
            this.Success(reset ? $"Line calendar reset to defaults ({ids.Count} line(s)) · plan re-flowed" : $"Saved for {ids.Count} line(s) · plan re-flowed");
        }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Shift), new { id = factoryId, lineId, month });
    }

    // ---------------------------------------------------------------- GH-05 Product line efficiency
    public async Task<IActionResult> Efficiency(Guid id)
    {
        var f = await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == id); if (f is null) return NotFound();
        var lines = await _db.Lines.Include(l => l.OrgNode).Where(l => l.FactoryId == id && l.IsActive).OrderBy(l => l.Code).ToListAsync();
        var pts = await _db.FactoryProductTypes.Where(x => x.FactoryId == id).Select(x => x.ProductType!).OrderBy(p => p.Name).ToListAsync();
        var lineIds = lines.Select(l => l.Id).ToList();
        var eff = (await _db.LineProductEfficiencies.Where(e => lineIds.Contains(e.LineId)).ToListAsync()).ToDictionary(e => (e.LineId, e.ProductTypeId), e => e.EfficiencyPct);
        return View(new EfficiencyVm { Factory = f, Lines = lines, ProductTypes = pts, Eff = eff, AllFactories = await ScopedFactories(_db).OrderBy(x => x.Name).ToListAsync() });
    }

    /// <summary>"Reset column": every line of the factory goes back to the factory default for this product type.</summary>
    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> ResetEfficiencyColumn(Guid factoryId, Guid productTypeId)
    {
        var lines = await _db.LineProductEfficiencies.Where(e => e.Line!.FactoryId == factoryId && e.ProductTypeId == productTypeId).Select(e => e.LineId).ToListAsync();
        try { foreach (var l in lines) await _plan.SetLineProductEfficiencyAsync(l, productTypeId, null, null); this.Success("Column reset to factory default"); }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Efficiency), new { id = factoryId });
    }

    public async Task<IActionResult> ExportEfficiency(Guid id)
    {
        var f = await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == id); if (f is null) return NotFound();
        var lines = await _db.Lines.Include(l => l.OrgNode).ThenInclude(n => n!.Parent).Where(l => l.FactoryId == id && l.IsActive).OrderBy(l => l.Code).ToListAsync();
        var pts = await _db.FactoryProductTypes.Where(x => x.FactoryId == id).Select(x => x.ProductType!).OrderBy(p => p.Name).ToListAsync();
        var ids = lines.Select(l => l.Id).ToList();
        var eff = (await _db.LineProductEfficiencies.Where(e => ids.Contains(e.LineId)).ToListAsync()).ToDictionary(e => (e.LineId, e.ProductTypeId), e => e.EfficiencyPct);
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Efficiency");
        var head = new[] { "Floor", "Section", "Line" }.Concat(pts.Select(p => p.Name)).ToArray();
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Range(1, 1, 1, head.Length).Style.Font.Bold = true;
        for (var r = 0; r < lines.Count; r++)
        {
            var l = lines[r]; ws.Cell(r + 2, 1).Value = FloorOf(l); ws.Cell(r + 2, 2).Value = SectionOf(l); ws.Cell(r + 2, 3).Value = l.Name;
            for (var c = 0; c < pts.Count; c++) if (eff.TryGetValue((l.Id, pts[c].Id), out var v)) ws.Cell(r + 2, c + 4).Value = v;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"efficiency-{f.Code}.xlsx");
    }

    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> SaveEfficiency(Guid factoryId)
    {
        var current = (await _db.LineProductEfficiencies.Where(e => e.Line!.FactoryId == factoryId).ToListAsync()).ToDictionary(e => (e.LineId, e.ProductTypeId), e => e.EfficiencyPct);
        var changes = new List<(Guid line, Guid pt, decimal? v)>();
        foreach (var key in Request.Form.Keys.Where(k => k.StartsWith("eff_")))
        {
            var parts = key[4..].Split('_');
            if (parts.Length != 2 || !Guid.TryParse(parts[0], out var l) || !Guid.TryParse(parts[1], out var p)) continue;
            var raw = Request.Form[key].ToString().Trim();
            decimal? v = null;
            if (raw != "")
            {
                if (!decimal.TryParse(raw, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d)) { this.Fail($"'{raw}' is not a number."); return RedirectToAction(nameof(Efficiency), new { id = factoryId }); }
                if (d < 1 || d > 150) { this.Fail("Efficiency must be between 1 and 150%."); return RedirectToAction(nameof(Efficiency), new { id = factoryId }); }
                v = d;
            }
            decimal? cur = current.TryGetValue((l, p), out var c) ? c : null;
            if (v != cur) changes.Add((l, p, v));
        }
        try { foreach (var c in changes) await _plan.SetLineProductEfficiencyAsync(c.line, c.pt, c.v, null); this.Success(changes.Count == 0 ? "Nothing changed." : $"{changes.Count} efficiency value(s) saved; strips re-flow from tomorrow."); }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Efficiency), new { id = factoryId });
    }

    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> BulkEfficiency(Guid factoryId, Guid productTypeId, decimal value)
    {
        if (value < 1 || value > 150) { this.Fail("Efficiency must be between 1 and 150%."); return RedirectToAction(nameof(Efficiency), new { id = factoryId }); }
        var lines = await _db.Lines.Where(l => l.FactoryId == factoryId && l.IsActive).Select(l => l.Id).ToListAsync();
        try { foreach (var l in lines) await _plan.SetLineProductEfficiencyAsync(l, productTypeId, value, null); this.Success($"Bulk edit applied to {lines.Count} line(s)."); }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Efficiency), new { id = factoryId });
    }

    // ---------------------------------------------------------------- GH-06 Map UoM
    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> SaveUom(Guid factoryId, string[] department, string[] uom)
    {
        if (!await ScopedFactories(_db).AnyAsync(f => f.Id == factoryId)) return NotFound();
        var pairs = department.Zip(uom, (d, u) => (d, u)).Where(x => !string.IsNullOrEmpty(x.u)).ToList();   // blank (bound as null) = department not mapped
        if (!pairs.Any(p => p.d == "Sewing")) { this.Fail("Sewing UoM is required."); return RedirectToAction(nameof(Index)); }
        if (pairs.Any(p => !UomOptions.Contains(p.u) || !Departments.Contains(p.d))) { this.Fail("Unknown department or unit of measure."); return RedirectToAction(nameof(Index)); }
        var existing = await _db.UomMappings.Where(u => u.FactoryId == factoryId).ToListAsync();
        foreach (var (d, u) in pairs)
        {
            var row = existing.FirstOrDefault(e => e.Department == d);
            if (row is null) _db.UomMappings.Add(new UomMapping { FactoryId = factoryId, Department = d, Uom = u }); else row.Uom = u;
        }
        _db.UomMappings.RemoveRange(existing.Where(e => pairs.All(p => p.d != e.Department)));
        _audit.Record("UomMapping", factoryId.ToString(), "Mapped UoM", "UPDATE", string.Join(", ", pairs.Select(p => $"{p.d}={p.u}")));
        await _db.SaveChangesAsync(); this.Success("UoM saved.");
        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------- GH-07 Machine availability upload
    /// <summary>Template for the machine availability upload: one row per line with this week's dates and its defaults.</summary>
    public async Task<IActionResult> MachinesTemplate(Guid factoryId)
    {
        var f = await ScopedFactories(_db).FirstOrDefaultAsync(x => x.Id == factoryId); if (f is null) return NotFound();
        var lines = await _db.Lines.Where(l => l.FactoryId == factoryId && l.IsActive).OrderBy(l => l.Code).ToListAsync();
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Availability");
        var head = new[] { "Line code", "From date (YYYY-MM-DD)", "To date (YYYY-MM-DD)", "Operators", "Working hours" };
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Range(1, 1, 1, head.Length).Style.Font.Bold = true;
        for (var r = 0; r < lines.Count; r++)
        {
            ws.Cell(r + 2, 1).Value = lines[r].Code; ws.Cell(r + 2, 2).Value = Today.AddDays(1).ToString("yyyy-MM-dd"); ws.Cell(r + 2, 3).Value = Today.AddDays(7).ToString("yyyy-MM-dd");
            ws.Cell(r + 2, 4).Value = lines[r].DefaultOperators; ws.Cell(r + 2, 5).Value = lines[r].DefaultHours;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"machine-availability-{f.Code}.xlsx");
    }

    /// <summary>Upload operators and working hours per line for date ranges (working days only; holidays skipped). Every row is checked first; nothing is saved if any row is wrong.</summary>
    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> UploadAvailability(Guid factoryId, IFormFile? file)
    {
        if (!await ScopedFactories(_db).AnyAsync(f => f.Id == factoryId)) return NotFound();
        if (file is null || file.Length == 0 || file.Length > 10_000_000 || Path.GetExtension(file.FileName).ToLowerInvariant() is not (".xlsx" or ".csv"))
        { this.Fail("Choose an .xlsx or .csv file (max 10 MB). Use Download template for the columns."); return RedirectToAction(nameof(Index)); }
        List<(int Row, Dictionary<string, string> Values)> rows;
        try { await using var st = file.OpenReadStream(); rows = OrderImportService.ReadRows(st, file.FileName); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException) { this.Fail("The file could not be read."); return RedirectToAction(nameof(Index)); }
        var lines = await _db.Lines.Where(l => l.FactoryId == factoryId && l.IsActive).ToListAsync();
        var errors = new List<string>(); var ok = new List<(Line line, DateOnly from, DateOnly to, int? ops, decimal? hrs)>();
        foreach (var (n, v) in rows)
        {
            string G(params string[] keys) { foreach (var k in keys) foreach (var kv in v) if (kv.Key.Replace(" ", "").StartsWith(k.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) return (kv.Value ?? "").Trim(); return ""; }
            var line = lines.FirstOrDefault(l => l.Code.Equals(G("Line code", "Line"), StringComparison.OrdinalIgnoreCase));
            if (line is null) { errors.Add($"Row {n}: unknown line code '{G("Line code", "Line")}'."); continue; }
            if (!OrderImportService.ParseDate(G("From"), out var from) || !OrderImportService.ParseDate(G("To"), out var to) || to < from) { errors.Add($"Row {n}: dates must be YYYY-MM-DD and To ≥ From."); continue; }
            if (from <= Today) { errors.Add($"Row {n}: changes start from tomorrow (past days are history)."); continue; }
            int? ops = null; decimal? hrs = null;
            if (G("Operators") != "") { if (!int.TryParse(G("Operators"), out var o) || o < 0) { errors.Add($"Row {n}: Operators must be a whole number."); continue; } ops = o; }
            if (G("Working hours", "Hours") != "") { if (!decimal.TryParse(G("Working hours", "Hours"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var h) || h < 0 || h > 24) { errors.Add($"Row {n}: Working hours must be 0–24."); continue; } hrs = h; }
            if (ops is null && hrs is null) { errors.Add($"Row {n}: give Operators or Working hours."); continue; }
            ok.Add((line, from, to, ops, hrs));
        }
        if (errors.Count > 0 || ok.Count == 0) { this.Fail(errors.Count > 0 ? $"Nothing saved - {errors.Count} row error(s): {string.Join(" ", errors.Take(3))}" : "The file has no rows."); return RedirectToAction(nameof(Index)); }
        try
        {
            foreach (var r in ok) await _plan.PutCalendarAsync(r.line.Id, r.from, r.to, new PlanningService.CalendarEdit(r.hrs, r.ops, null, null, null, "Machine availability upload", false, false, false, false, false), null);
            this.Success($"{ok.Count} row(s) applied · plan re-flowed");
        }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.MastersEdit)]
    public async Task<IActionResult> UploadMachines(Guid factoryId, IFormFile? file)
    {
        if (!await ScopedFactories(_db).AnyAsync(f => f.Id == factoryId)) return NotFound();
        if (file is null || file.Length == 0 || file.Length > 10_000_000 || Path.GetExtension(file.FileName).ToLowerInvariant() is not (".xlsx" or ".csv"))
        { this.Fail("Choose an .xlsx or .csv file (max 10 MB) with columns: Line, Date, MachineType, Count."); return RedirectToAction(nameof(Index)); }
        List<(int Row, Dictionary<string, string> Values)> rows;
        try { await using var s = file.OpenReadStream(); rows = OrderImportService.ReadRows(s, file.FileName); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException) { this.Fail("The file could not be read."); return RedirectToAction(nameof(Index)); }
        var lines = await _db.Lines.Where(l => l.FactoryId == factoryId).ToListAsync();
        var errors = new List<string>(); var parsed = new List<(Line line, DateOnly date, string type, int count)>();
        foreach (var (n, v) in rows)
        {
            string G(string k) => v.TryGetValue(k, out var x) ? x.Trim() : "";
            var line = lines.FirstOrDefault(l => l.Code.Equals(G("Line"), StringComparison.OrdinalIgnoreCase));
            if (line is null) { errors.Add($"Row {n}: unknown line '{G("Line")}'."); continue; }
            if (!OrderImportService.ParseDate(G("Date"), out var date)) { errors.Add($"Row {n}: '{G("Date")}' is not a valid date."); continue; }
            if (G("MachineType") == "") { errors.Add($"Row {n}: MachineType is required."); continue; }
            if (!int.TryParse(G("Count"), out var count) || count < 0) { errors.Add($"Row {n}: Count must be a whole number, 0 or more."); continue; }
            parsed.Add((line, date, G("MachineType"), count));
        }
        if (errors.Count > 0 || parsed.Count == 0) { this.Fail(errors.Count > 0 ? $"Nothing saved - {errors.Count} row error(s): {string.Join(" ", errors.Take(3))}" : "The file has no rows."); return RedirectToAction(nameof(Index)); }
        var existing = await _db.MachineAvailabilities.Where(m => m.Line!.FactoryId == factoryId).ToListAsync();
        foreach (var (line, date, type, count) in parsed)
        {
            var row = existing.FirstOrDefault(m => m.LineId == line.Id && m.Date == date && m.MachineType == type);
            if (row is null) _db.MachineAvailabilities.Add(new MachineAvailability { LineId = line.Id, Date = date, MachineType = type, Count = count }); else row.Count = count;
        }
        _audit.Record("MachineAvailability", factoryId.ToString(), "Uploaded machine availability", "UPDATE", $"{parsed.Count} row(s)");
        await _db.SaveChangesAsync(); this.Success($"{parsed.Count} machine availability row(s) saved.");
        return RedirectToAction(nameof(Index));
    }
}

public class ShiftVm
{
    public Factory Factory { get; set; } = new();
    public List<Line> Lines { get; set; } = new();
    public Line? Line { get; set; }
    public DateOnly Month { get; set; }
    public List<PlanningService.CalendarDay> Calendar { get; set; } = new();
    public List<Holiday> Holidays { get; set; } = new();
    public List<Factory> AllFactories { get; set; } = new();
}

public class EfficiencyVm
{
    public Factory Factory { get; set; } = new();
    public List<Line> Lines { get; set; } = new();
    public List<MasterAttribute> ProductTypes { get; set; } = new();
    public Dictionary<(Guid, Guid), decimal> Eff { get; set; } = new();
    public List<Factory> AllFactories { get; set; } = new();
}
