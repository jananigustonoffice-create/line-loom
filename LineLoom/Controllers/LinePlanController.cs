using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class LinePlanVm
{
    public OrderBookRegion Region { get; set; }
    public List<PlanLine> Lines { get; set; } = new();
    /// <summary>Cut page: MIE PO → size → pieces, for the orders of the factory shown.</summary>
    public Dictionary<string, Dictionary<string, int>> PoSizes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<Guid, (int Orders, int Pcs, int Late, DateOnly? Until)> Summary { get; set; } = new();
    public PlanLine? Line { get; set; }
    public List<PlanRow> Rows { get; set; } = new();
    public Dictionary<Guid, PlanDates> Dates { get; set; } = new();
    public List<PlanHoliday> Holidays { get; set; } = new();
    public List<PlanCalendarYear> CalendarYears { get; set; } = new();
    public bool CanLock { get; set; }
    public bool History { get; set; }
    /// <summary>The Cut Plan tab: the line's open orders by cut date.</summary>
    public bool CutPlan { get; set; }
    /// <summary>Pieces entered in the last two weeks, for the achievement of the previous day.</summary>
    public List<CutHistory> CutHistory { get; set; } = new();
    public PlanRow? Editing { get; set; }
    /// <summary>Row → main category, for the category cards.</summary>
    public Dictionary<Guid, string> MainCategories { get; set; } = new();
    public bool CanEdit { get; set; }
    /// <summary>Models of the Order Book Master, to fill a new order in.</summary>
    public List<PlanModel> Models { get; set; } = new();
    /// <summary>Columns the planners added themselves, oldest first.</summary>
    public List<OrderBookMaster> Columns { get; set; } = new();
    /// <summary>Built-in columns the planners gave their own formula.</summary>
    public List<OrderBookMaster> Changed { get; set; } = new();
    /// <summary>MIE POs of this order book, suggested while typing: the PO and what is on it.</summary>
    public List<(string Po, string Hint)> Pos { get; set; } = new();
    /// <summary>Values already used on this plan, offered while typing.</summary>
    public Dictionary<string, List<string>> Used { get; set; } = new();
}

public record PlanModel(string Name, decimal? Smv, string? FabricQul, string? Description);


/// <summary>Daily figures of one row, as typed in the plan table.</summary>
public class PlanDaily
{
    public Guid Id { get; set; }
    /// <summary>MM cargo handover date as on screen, and as it was when the page opened: only a change is kept.</summary>
    public DateOnly? Cargo { get; set; }
    public DateOnly? CargoWas { get; set; }
    public int? CutQty { get; set; }
    public int? InputQty { get; set; }
    public int? OutputQty { get; set; }
    public string? Fab { get; set; }
    public string? SewingTrims { get; set; }
    public string? Zip { get; set; }
    public string? Thread { get; set; }
    public string? PackingTrims { get; set; }
    public string? Note { get; set; }
    public string? Tag { get; set; }
    public Dictionary<string, string?>? Extra { get; set; }
    public string? FabEta { get; set; }
    public string? SewingEta { get; set; }
    public string? ZipEta { get; set; }
    public string? ThreadEta { get; set; }
    public string? PackingEta { get; set; }
    public string? BlComments { get; set; }
    public string? Backlog { get; set; }
    public string? StoresFab { get; set; }
    public string? StoresAcc { get; set; }
    public string? FixedEtd { get; set; }
    public string? Pp { get; set; }
    public string? SizeSet { get; set; }
    public string? PpMeeting { get; set; }
    public string? SheetStatus { get; set; }
    public string? Ax { get; set; }
    public string? Button { get; set; }
}

/// <summary>Factory → line → orders in sewing sequence. Replaces the PROD.PLAN workbook.</summary>
[Route("LinePlan")]
public class LinePlanController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public LinePlanController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    /// <summary>Back to the plan the line belongs to (SL or MM).</summary>
    private IActionResult Back(Guid? line, string extra = "", OrderBookRegion region = OrderBookRegion.SL)
    {
        if (line != null) region = _db.PlanLines.Where(l => l.Id == line).Select(l => (OrderBookRegion?)l.Region).FirstOrDefault() ?? region;
        return Redirect("/LinePlan/" + OrderBookRules.Slug(region) + (line != null ? "?line=" + line + extra : ""));
    }
    private static string? Cut(string? s, int max) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s; }

    private async Task<List<PlanHoliday>> CalendarAsync(OrderBookRegion region) => await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == region).ToListAsync();

    private async Task<List<PlanCalendarYear>> YearsAsync(OrderBookRegion region) => await _db.PlanCalendarYears.AsNoTracking().Where(y => y.Region == region).ToListAsync();

    /// <summary>"L6- BL", "BL10", "11VS(M)": sheet names sort by their line number.</summary>
    private static int LineNo(string name) => int.TryParse(System.Text.RegularExpressions.Regex.Match(name, @"\d+").Value, out var n) ? n : int.MaxValue;

    private async Task<List<OrderBookMaster>> ColumnsAsync() => await _db.OrderBookMasters.AsNoTracking().Where(m => m.Kind == ObMasterKind.PlanColumn && m.Active).OrderBy(m => m.CreatedAt).ToListAsync();

    [HttpGet("")]
    public IActionResult Home() => Redirect("/LinePlan/SL");

    /// <summary>SL Cut / MM Cut: the cutting tracker as a page of its own.</summary>
    [HttpGet("~/CutTracker/{region}")]
    public async Task<IActionResult> CutTracker(OrderBookRegion region, Guid? line)
    {
        var shown = await Index(region, line, "cut", null);
        return shown is ViewResult { Model: LinePlanVm vm } ? View("CutTracker", vm) : shown;
    }

    [HttpGet("{region}")]
    public async Task<IActionResult> Index(OrderBookRegion region, Guid? line, string? tab, Guid? edit)
    {
        var vm = new LinePlanVm { Region = region, History = tab == "history", CutPlan = tab == "cut", CanEdit = Me.Has(Permissions.OrdersEdit) };
        vm.Lines = (await _db.PlanLines.AsNoTracking().Where(l => l.Region == region).Include(l => l.Rows).AsSplitQuery().ToListAsync())
            .OrderBy(l => l.Factory, StringComparer.OrdinalIgnoreCase).ThenBy(l => LineNo(l.Name)).ThenBy(l => l.Name).ToList();
        vm.CanLock = Me.Has(Permissions.ConfigEdit);
        vm.CalendarYears = await YearsAsync(region);
        vm.Holidays = await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == region).OrderBy(h => h.Date).ToListAsync();
        foreach (var l in vm.Lines.Where(_ => !vm.CutPlan))   // the line cards of the plan are not on the cut page
        {
            var open = l.Rows.Where(r => !r.Completed).ToList();
            var d = LinePlanner.Schedule(l, open, vm.Holidays, Today);
            vm.Summary[l.Id] = (open.Count, open.Sum(r => r.ToSew), d.Values.Count(x => x.Late), d.Count > 0 ? d.Values.Max(x => x.Output) : null);
        }
        var planColumns = await ColumnsAsync();
        vm.Columns = planColumns.Where(c => PlanFormula.ChangeableName(c.Name) == null).ToList();
        vm.Changed = planColumns.Where(c => PlanFormula.ChangeableName(c.Name) != null).ToList();
        vm.Line = vm.Lines.FirstOrDefault(l => l.Id == line) ?? vm.Lines.FirstOrDefault();
        if (vm.Line != null)
        {
            // the running plan has the open orders only; the completed ones have their own view (tab=history)
            vm.Rows = vm.Line.Rows.Where(r => r.Completed == vm.History).OrderBy(r => r.Seq).ToList();
            // a line that follows the sheet shows the sheet's dates for finished orders too (History)
            var sheetLine = vm.Line.Rows.Any(r => r.StartAt != null);
            vm.Dates = LinePlanner.Schedule(vm.Line, vm.Line.Rows.Where(r => sheetLine || !r.Completed || (region == OrderBookRegion.SL && r.SheetOutput != null)), vm.Holidays, Today);
            vm.Editing = vm.Line.Rows.FirstOrDefault(r => r.Id == edit);
        }
        if (!vm.CutPlan && vm.Rows.Count > 0)
        {
            var lines = await _db.OrderBook.AsNoTracking().Where(e => !e.Cancelled && e.MainCategory != null && e.MainCategory != "")
                .Select(e => new PlanMainCategory.Book(e.MiePo, e.Model, e.Category, e.MainCategory)).ToListAsync();
            var names = await _db.OrderBookMasters.AsNoTracking()
                .Where(m => m.Active && (m.Kind == ObMasterKind.Model || m.Kind == ObMasterKind.Category || m.Kind == ObMasterKind.MainCategory)).ToListAsync();
            var main = new PlanMainCategory(lines, names);
            vm.MainCategories = vm.Rows.ToDictionary(r => r.Id, main.Of);
        }
        if (vm.CutPlan && vm.Line != null)
        {
            var from = Today.AddDays(-14);
            if (region == OrderBookRegion.SL)
            {
                var pos = vm.Lines.Where(l => l.Factory == vm.Line.Factory).SelectMany(l => l.Rows).Where(r => !r.Completed && !string.IsNullOrWhiteSpace(r.MiePo)).Select(r => r.MiePo!.Trim()).Distinct().ToList();
                foreach (var s in await _db.PoSizes.AsNoTracking().Where(s => pos.Contains(s.MiePo)).ToListAsync()) vm.PoSizes[s.MiePo] = s.Values();
            }
            // every line of the region: the dashboard's scoreboard compares the factories; the factory views pick their own lines
            var regionIds = vm.Lines.Select(l => l.Id).ToList();
            vm.CutHistory = await _db.CutHistory.AsNoTracking().Where(h => regionIds.Contains(h.LineId) && h.Date >= from).ToListAsync();
        }
        if (vm.CanEdit && vm.Line != null && !vm.CutPlan)   // the order entry lists are not needed on the cut page
        {
            var everything = await _db.OrderBookMasters.AsNoTracking().Where(m => m.Active).OrderBy(m => m.Name).ToListAsync();
            var master = everything.Where(m => m.Kind == ObMasterKind.Model).ToList();
            vm.Models = master.Select(m => new PlanModel(m.Name, region == OrderBookRegion.SL ? m.Smv ?? m.SmvIntl : m.SmvIntl ?? m.Smv, m.Quality, m.Category ?? m.MainCategory)).ToList();
            var all = vm.Lines.SelectMany(l => l.Rows).ToList();
            List<string> Distinct(Func<PlanRow, string?> pick) => all.Select(pick).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v).ToList();
            vm.Used = new() { ["Ct"] = Distinct(r => r.Ct), ["Cust"] = Distinct(r => r.Cust), ["Prio"] = Distinct(r => r.Prio), ["Specification"] = Distinct(r => r.Specification), ["Description"] = Distinct(r => r.Description), ["FabricQul"] = Distinct(r => r.FabricQul), ["Color"] = Distinct(r => r.Color) };
            List<string> Merged(IEnumerable<string?> names, IEnumerable<string> used) => names.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Concat(used).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v).ToList();
            vm.Used["Description"] = Merged(everything.Where(m => m.Kind is ObMasterKind.Category or ObMasterKind.MainCategory).Select(m => (string?)m.Name), vm.Used["Description"]);
            vm.Used["FabricQul"] = Merged(master.Select(m => m.Quality), vm.Used["FabricQul"]);
            // each of these has its own list in the master, plus what the plan already uses
            foreach (var plan in PlanMasters.All)
            {
                var used = all.SelectMany(r => PlanMasters.Values(plan.Material, plan.Value(r)));
                var names = everything.Where(m => m.Kind == plan.Kind).Select(m => (string?)m.Name).Concat(plan.Material ? new[] { "OK", "Pending" } : Array.Empty<string>());
                var key = plan.Kind.ToString();
                vm.Used[key] = Merged(names, vm.Used.TryGetValue(key, out var had) ? had.Concat(used) : used);
            }
            var book = await _db.OrderBook.AsNoTracking().Where(e => e.Region == region && !e.Cancelled && e.MiePo != null && e.MiePo != "")
                .Select(e => new { e.MiePo, e.Model, e.Colour, e.Qty, e.RequiredDate }).ToListAsync();
            vm.Pos = book.GroupBy(e => e.MiePo!.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Key)
                .Select(g => (g.Key, $"{string.Join(", ", g.Select(x => x.Model).Distinct().Take(3))} · {(g.Count() == 1 ? "colour " + g.First().Colour : g.Count() + " lines")} · {g.Sum(x => x.Qty):N0} pcs")).ToList();
        }
        return View("Index", vm);
    }

    // ---------------------------------------------------------------- lines
    [HttpPost("SaveLine")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> SaveLine(OrderBookRegion region, Guid? id, string? factory, string? name, int operators, int minutes, decimal attendance, decimal spread, decimal efficiency, DateOnly? freeFrom,
        int? inputBefore, int? cutBefore, int? markerBefore, int? stockAfter, int? exFactoryAfter, int? dueBefore)
    {
        if (new[] { inputBefore, cutBefore, markerBefore, stockAfter, exFactoryAfter, dueBefore }.Any(v => v is < 0 or > 365)) { this.Fail("The formula day numbers must be from 0 to 365."); return Back(id, "", region); }
        var f = Cut(factory, 60); var n = Cut(name, 40);
        if (f == null || n == null) { this.Fail("Type the factory and the line name."); return Back(id, "", region); }
        if (operators < 1 || minutes < 1 || attendance <= 0 || spread <= 0 || efficiency is <= 0 or > 150) { this.Fail("Operators, minutes, attendance, spread and efficiency must be more than zero."); return Back(id, "", region); }
        if (await _db.PlanLines.AnyAsync(l => l.Factory == f && l.Name == n && l.Id != id)) { this.Fail($"{f} already has a line called {n}."); return Back(id, "", region); }
        var line = id == null ? new PlanLine() : await _db.PlanLines.FirstOrDefaultAsync(l => l.Id == id);
        if (line == null) return NotFound();
        if (id == null) { line.Region = region; _db.PlanLines.Add(line); }
        line.Factory = f; line.Name = n; line.Operators = operators; line.Minutes = minutes; line.Attendance = attendance; line.Spread = spread;
        line.Efficiency = efficiency > 1.5m ? efficiency / 100m : efficiency;      // 75 and 0.75 both mean 75 %
        line.FreeFrom = freeFrom;
        // an empty box keeps the number the line already has
        line.InputBefore = inputBefore ?? line.InputBefore; line.CutBefore = cutBefore ?? line.CutBefore; line.MarkerBefore = markerBefore ?? line.MarkerBefore;
        line.StockAfter = stockAfter ?? line.StockAfter; line.ExFactoryAfter = exFactoryAfter ?? line.ExFactoryAfter; line.DueBefore = dueBefore ?? line.DueBefore;
        _audit.Record("LinePlan", line.Id.ToString(), $"Line {f} {n} saved", id == null ? "Create" : "Update",
            $"Formula days: input {line.InputBefore}, cut {line.CutBefore}, marker {line.MarkerBefore}, stock {line.StockAfter}, EXW {line.ExFactoryAfter}, date {line.DueBefore}");
        await _db.SaveChangesAsync();
        this.Success("Line saved.");
        return Back(line.Id);
    }

    [HttpPost("DeleteLine")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> DeleteLine(Guid id)
    {
        var line = await _db.PlanLines.Include(l => l.Rows).FirstOrDefaultAsync(l => l.Id == id);
        if (line == null) return NotFound();
        if (line.Rows.Count > 0) { this.Fail("This line still has orders. Move or delete them first."); return Back(id); }
        _db.PlanLines.Remove(line);
        _audit.Record("LinePlan", line.Id.ToString(), $"Line {line.Factory} {line.Name} deleted", "Delete");
        await _db.SaveChangesAsync();
        return Back(null, "", line.Region);
    }

    // ---------------------------------------------------------------- orders on a line
    /// <summary>Order book lines for a typed PO, so nothing is typed twice.</summary>
    [HttpGet("FindPo")]
    public async Task<IActionResult> FindPo(string? po, OrderBookRegion region)
    {
        po = po?.Trim();
        if (string.IsNullOrEmpty(po) || po.Length < 4) return Json(Array.Empty<object>());
        var found = await _db.OrderBook.AsNoTracking().Where(e => e.Region == region && !e.Cancelled && (e.MiePo == po || e.D365Po == po)).Take(20).ToListAsync();
        return Json(found.Select(e => new
        {
            miePo = e.MiePo, d365Po = e.D365Po, model = e.Model, description = e.Category ?? e.MainCategory, fabricQul = e.Quality, color = e.Colour,
            smv = e.Smv, etd = e.RequiredDate?.ToString("yyyy-MM-dd"), qty = e.Qty, produced = e.ProducedQty, book = OrderBookRules.Title(e.Region),
        }));
    }

    [HttpPost("SaveRow")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> SaveRow(Guid lineId, Guid? id, [Bind(Prefix = "r")] PlanRow input, bool addMaster, bool addValues, Dictionary<string, string?> extra)
    {
        var line = await _db.PlanLines.Include(l => l.Rows).FirstOrDefaultAsync(l => l.Id == lineId);
        if (line == null) return NotFound();
        var model = Cut(input.Model, 60);
        if (model == null || input.Qty <= 0 || input.Smv <= 0) { this.Fail("Model, quantity and Sw mn are needed."); return Back(lineId, id != null ? "&edit=" + id : ""); }
        var row = id == null ? new PlanRow { LineId = lineId, Seq = line.Rows.Count == 0 ? 1 : line.Rows.Max(r => r.Seq) + 1 } : line.Rows.FirstOrDefault(r => r.Id == id);
        if (row == null) return NotFound();
        if (id == null) _db.PlanRows.Add(row);
        static decimal? Pct(decimal? v) => v is > 0 ? v > 1.5m ? v / 100m : v : null;
        row.Ct = Cut(input.Ct, 30); row.Cust = Cut(input.Cust, 60); row.Prio = Cut(input.Prio, 30); row.Specification = Cut(input.Specification, 80);
        row.MiePo = Cut(input.MiePo, 40); row.D365Po = Cut(input.D365Po, 40); row.Model = model; row.Description = Cut(input.Description, 100);
        row.FabricQul = Cut(input.FabricQul, 60); row.Color = Cut(input.Color, 60); row.Smv = input.Smv; row.Etd = input.Etd;
        row.Confirmed = Cut(input.Confirmed, 30); row.Exw = Cut(input.Exw, 30); row.Qty = input.Qty;
        row.PlannedEff = Pct(input.PlannedEff); row.Eff = Pct(input.Eff); row.Operators = input.Operators is > 0 ? input.Operators : null; row.ExtraDays = Math.Clamp(input.ExtraDays, 0, 365);
        row.CutQty = Math.Max(0, input.CutQty); row.InputQty = Math.Max(0, input.InputQty); row.OutputQty = Math.Max(0, input.OutputQty);
        row.Note = Cut(input.Note, 500); row.Tag = PlanTags.Valid(input.Tag);
        row.Fab = Cut(input.Fab, 1000); row.SewingTrims = Cut(input.SewingTrims, 1000); row.Zip = Cut(input.Zip, 1000); row.Thread = Cut(input.Thread, 1000); row.PackingTrims = Cut(input.PackingTrims, 1000);
        row.FabEta = Cut(input.FabEta, 1000); row.SewingEta = Cut(input.SewingEta, 1000); row.ZipEta = Cut(input.ZipEta, 1000); row.ThreadEta = Cut(input.ThreadEta, 1000); row.PackingEta = Cut(input.PackingEta, 1000);
        row.BlComments = Cut(input.BlComments, 200); row.Backlog = Cut(input.Backlog, 60); row.StoresFab = Cut(input.StoresFab, 60); row.StoresAcc = Cut(input.StoresAcc, 60); row.FixedEtd = Cut(input.FixedEtd, 60);
        row.ActEtd = input.ActEtd; row.SheetStatus = Cut(input.SheetStatus, 60); row.Ax = Cut(input.Ax, 500); row.Button = Cut(input.Button, 500);
        if (line.Region == OrderBookRegion.International) { row.Pp = Cut(input.Pp, 60); row.SizeSet = Cut(input.SizeSet, 60); row.PpMeeting = Cut(input.PpMeeting, 60); }
        var newModel = addMaster && !await _db.OrderBookMasters.AnyAsync(m => m.Kind == ObMasterKind.Model && m.Name == model);
        if (newModel)
        {
            var master = new OrderBookMaster { Kind = ObMasterKind.Model, Name = model, Quality = row.FabricQul, Category = row.Description };
            if (line.Region == OrderBookRegion.SL) master.Smv = row.Smv; else master.SmvIntl = row.Smv;
            _db.OrderBookMasters.Add(master);
            _audit.Record("OrderBookMaster", master.Id.ToString(), $"Model {model} added from the {line.Name} plan", "Create");
        }
        row.SetExtra(extra, (await ColumnsAsync()).Select(x => x.Id));
        var newValues = new List<string>();
        if (addValues)
        {
            foreach (var plan in PlanMasters.All)
                foreach (var value in PlanMasters.Values(plan.Material, plan.Value(row)))
                {
                    if (await _db.OrderBookMasters.AnyAsync(m => m.Kind == plan.Kind && m.Name == value)) continue;
                    _db.OrderBookMasters.Add(new OrderBookMaster { Kind = plan.Kind, Name = value });
                    newValues.Add($"{plan.Label} {value}");
                }
            if (newValues.Count > 0) _audit.Record("OrderBookMaster", null, $"Added from the {line.Name} plan: {string.Join(", ", newValues)}", "Create");
        }
        _audit.Record("LinePlan", row.Id.ToString(), $"{line.Name}: {(id == null ? "added" : "changed")} {row.MiePo} model {row.Model}, {row.Qty:N0} pcs", id == null ? "Create" : "Update");
        await _db.SaveChangesAsync();
        this.Success((id == null ? "Order added to the line." : "Order saved.") + (newModel ? $" Model {model} added to Order Book Master." : "") + (newValues.Count > 0 ? $" {newValues.Count} new value(s) added to the master lists." : ""));
        return Back(lineId);
    }

    /// <summary>The daily update: quantities, material and notes of every row on the screen.</summary>
    [HttpPost("SaveDaily")]
    [RequirePermission(Permissions.OrdersEdit)]
    [RequestFormLimits(ValueCountLimit = 50000)]
    public async Task<IActionResult> SaveDaily(Guid lineId, List<PlanDaily> rows)
    {
        var region = await _db.PlanLines.Where(l => l.Id == lineId).Select(l => l.Region).FirstOrDefaultAsync();
        var existing = await _db.PlanRows.Where(r => r.LineId == lineId).ToDictionaryAsync(r => r.Id);
        var changed = 0; var done = 0;
        var columns = (await ColumnsAsync()).Select(x => x.Id).ToList();
        foreach (var d in rows)
        {
            if (!existing.TryGetValue(d.Id, out var r)) continue;
            var was = r.Completed;
            r.CutQty = Math.Max(0, d.CutQty ?? 0); r.InputQty = Math.Max(0, d.InputQty ?? 0); r.OutputQty = Math.Max(0, d.OutputQty ?? 0);
            r.Fab = Cut(d.Fab, 1000); r.SewingTrims = Cut(d.SewingTrims, 1000); r.Zip = Cut(d.Zip, 1000); r.Thread = Cut(d.Thread, 1000); r.PackingTrims = Cut(d.PackingTrims, 1000);
            r.Note = Cut(d.Note, 500); r.Tag = PlanTags.Valid(d.Tag);
            r.FabEta = Cut(d.FabEta, 1000); r.SewingEta = Cut(d.SewingEta, 1000); r.ZipEta = Cut(d.ZipEta, 1000); r.ThreadEta = Cut(d.ThreadEta, 1000); r.PackingEta = Cut(d.PackingEta, 1000);
            r.BlComments = Cut(d.BlComments, 200); r.Backlog = Cut(d.Backlog, 60); r.StoresFab = Cut(d.StoresFab, 60); r.StoresAcc = Cut(d.StoresAcc, 60); r.FixedEtd = Cut(d.FixedEtd, 60);
            r.SheetStatus = Cut(d.SheetStatus, 60); r.Ax = Cut(d.Ax, 500); r.Button = Cut(d.Button, 500);
            // the PP columns are on the MM screen only
            if (region == OrderBookRegion.International) { r.Pp = Cut(d.Pp, 60); r.SizeSet = Cut(d.SizeSet, 60); r.PpMeeting = Cut(d.PpMeeting, 60); }
            if (d.Extra != null) r.SetExtra(d.Extra, columns);
            // a typed cargo date is kept; clearing it goes back to Stock + 7
            if (region == OrderBookRegion.International && d.Cargo != d.CargoWas) r.ActEtd = d.Cargo;
            if (_db.Entry(r).State == EntityState.Modified) changed++;
            if (!was && r.Completed) done++;
        }
        if (changed > 0) _audit.Record("LinePlan", lineId.ToString(), $"Daily update: {changed} order(s)", "Update");
        await _db.SaveChangesAsync();
        this.Success(changed == 0 ? "Nothing changed." : $"{changed} order(s) updated" + (done > 0 ? $", {done} completed." : "."));
        return Back(lineId);
    }

    /// <summary>New sewing sequence after dragging: the ids in their new order.</summary>
    [HttpPost("Reorder")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Reorder(Guid lineId, Guid[] ids)
    {
        var all = await _db.PlanRows.Where(r => r.LineId == lineId).ToListAsync();
        var before = all.OrderBy(r => r.Seq).ToList();
        var rows = all.Where(r => !r.Completed).ToDictionary(r => r.Id);
        // the open orders swap places among the numbers they already have, so finished orders stay where they are (as in the sheet)
        var slots = new Queue<int>(rows.Values.Select(r => r.Seq).OrderBy(n => n));
        var order = ids.Where(rows.ContainsKey).Distinct().Select(id => rows[id]).ToList();
        order.AddRange(rows.Values.Where(r => !order.Contains(r)).OrderBy(r => r.Seq));
        foreach (var r in order) r.Seq = slots.Dequeue();
        LinePlanner.KeepLineStart(before, all.OrderBy(r => r.Seq).ToList());
        _audit.Record("LinePlan", lineId.ToString(), "Sewing sequence changed", "Update");
        await _db.SaveChangesAsync();
        return Back(lineId);
    }

    [HttpPost("MoveRow")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> MoveRow(Guid id, Guid toLine)
    {
        var row = await _db.PlanRows.FirstOrDefaultAsync(r => r.Id == id);
        if (row == null || !await _db.PlanLines.AnyAsync(l => l.Id == toLine)) return NotFound();
        var from = row.LineId;
        await LeaveLineAsync(row);
        row.Seq = (await _db.PlanRows.Where(r => r.LineId == toLine).MaxAsync(r => (int?)r.Seq) ?? 0) + 1;
        row.LineId = toLine;
        row.StartAt = null; // at the end of the new line it follows the order above it
        _audit.Record("LinePlan", row.Id.ToString(), $"Order {row.MiePo} model {row.Model} moved to another line", "Update");
        await _db.SaveChangesAsync();
        this.Success("Order moved to the end of that line.");
        return Back(from);
    }

    /// <summary>An order leaves its line: when it was first, the line's start date passes to the next order.</summary>
    private async Task LeaveLineAsync(PlanRow row)
    {
        var before = await _db.PlanRows.Where(r => r.LineId == row.LineId).OrderBy(r => r.Seq).ToListAsync();
        LinePlanner.KeepLineStart(before, before.Where(r => r.Id != row.Id).ToList());
    }

    [HttpPost("DeleteRow")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> DeleteRow(Guid id)
    {
        var row = await _db.PlanRows.FirstOrDefaultAsync(r => r.Id == id);
        if (row == null) return NotFound();
        await LeaveLineAsync(row);
        _db.PlanRows.Remove(row);
        _audit.Record("LinePlan", row.Id.ToString(), $"Removed order {row.MiePo} model {row.Model} from the plan", "Delete");
        await _db.SaveChangesAsync();
        return Back(row.LineId);
    }

    // ---------------------------------------------------------------- holidays
    [HttpPost("Holiday")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Holiday(OrderBookRegion region, Guid? line, DateOnly? date, string? name, Guid? remove, bool closed)
    {
        var years = await YearsAsync(region);
        IActionResult Locked(int year) { this.Fail($"The {year} calendar is locked. Unlock the year first."); return Back(line, "", region); }
        if (remove != null)
        {
            var h = await _db.PlanHolidays.FirstOrDefaultAsync(x => x.Id == remove && x.Region == region);
            if (h != null)
            {
                if (PlanCalendarYear.IsLocked(years, h.Date.Year, Today)) return Locked(h.Date.Year);
                // a holiday the Excel dates allow for is kept as an opened day, so that the plan moves back
                var normal = h.Date.DayOfWeek == DayOfWeek.Sunday;
                if (h.SheetClosed is { } inSheet && inSheet != normal) h.Closed = normal;
                else _db.PlanHolidays.Remove(h);
                _audit.Record("LinePlan", h.Id.ToString(), $"Calendar {h.Date:dd-MM-yyyy}: removed", "Delete");
            }
        }
        else if (date is { } d)
        {
            if (PlanCalendarYear.IsLocked(years, d.Year, Today)) return Locked(d.Year);
            // a date already on the calendar is changed (closed to open or back), not added twice
            var day = await _db.PlanHolidays.FirstOrDefaultAsync(x => x.Region == region && x.Date == d);
            if (day == null) _db.PlanHolidays.Add(day = new PlanHoliday { Region = region, Date = d, Name = Cut(name, 100) ?? (closed ? "Holiday" : "Working day") });
            else day.Name = Cut(name, 100) ?? day.Name;
            day.Closed = closed;
            _audit.Record("LinePlan", day.Id.ToString(), $"Calendar {d:dd-MM-yyyy}: factory {(closed ? "closed" : "open")}", "Update");
        }
        await _db.SaveChangesAsync();
        return Back(line, "", region);
    }

    /// <summary>Locks a finished year, or opens one again.</summary>
    [HttpPost("CalendarLock")]
    [RequirePermission(Permissions.ConfigEdit)]
    public async Task<IActionResult> CalendarLock(OrderBookRegion region, Guid? line, int year, bool locked)
    {
        if (year is < 2000 or > 2100) return NotFound();
        var row = await _db.PlanCalendarYears.FirstOrDefaultAsync(y => y.Region == region && y.Year == year);
        if (row == null) _db.PlanCalendarYears.Add(row = new PlanCalendarYear { Region = region, Year = year });
        row.Locked = locked;
        _audit.Record("LinePlan", row.Id.ToString(), $"{(region == OrderBookRegion.SL ? "SL" : "MM")} calendar {year} {(locked ? "locked" : "unlocked")}", "Update");
        await _db.SaveChangesAsync();
        this.Success($"{year} calendar {(locked ? "locked" : "open for changes")}.");
        return Back(line, "", region);
    }

    private static readonly string[] CalendarHeads = { "Date", "Holiday name", "Factory (Closed / Open)" };

    /// <summary>The calendar as it is now, in the layout the upload reads (empty the first time).</summary>
    [HttpGet("CalendarExcel")]
    public async Task<IActionResult> CalendarExcel(OrderBookRegion region)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Calendar");
        for (var i = 0; i < CalendarHeads.Length; i++) ws.Cell(1, i + 1).Value = CalendarHeads[i];
        ws.Row(1).Style.Font.Bold = true; ws.SheetView.FreezeRows(1);
        var n = 2;
        foreach (var h in (await CalendarAsync(region)).OrderBy(h => h.Date))
        {
            ws.Cell(n, 1).Value = h.Date.ToDateTime(TimeOnly.MinValue); ws.Cell(n, 2).Value = h.Name; ws.Cell(n, 3).Value = h.Closed ? "Closed" : "Open";
            n++;
        }
        ws.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";
        ws.Column(1).Width = 14; ws.Column(2).Width = 48; ws.Column(3).Width = 24;
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Working-calendar-{(region == OrderBookRegion.SL ? "SL" : "MM")}.xlsx");
    }

    /// <summary>Adds or changes the dates of the file; dates not in the file stay. Nothing is saved when any row is wrong.</summary>
    [HttpPost("CalendarUpload")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> CalendarUpload(OrderBookRegion region, Guid? line, IFormFile? file)
    {
        IActionResult Stop(string why) { this.Fail(why); return Back(line, "", region); }
        if (file == null || file.Length == 0) return Stop("Choose the calendar file (PDF or Excel).");
        var isPdf = file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        if (!isPdf && !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return Stop($"{file.FileName}: upload a .pdf or .xlsx file (a ZIP must be opened first).");
        if (file.Length > 2_000_000) return Stop($"{file.FileName} is bigger than 2 MB.");
        var rows = new Dictionary<DateOnly, (string? Name, bool Closed)>();
       
        var errors = new List<string>();
        var noDate = new List<string>();
        if (isPdf)
        {
            CalendarPdf pdf;
            try { using var stream = file.OpenReadStream(); pdf = CalendarPdfReader.Read(stream); }
            catch (Exception) { return Stop("This PDF could not be read."); }
            if (pdf.Error != null) return Stop("Nothing was saved. " + pdf.Error);
            if (pdf.Myanmar && region != OrderBookRegion.International) return Stop("Nothing was saved. This is a Myanmar calendar: upload it on the MM Line Plan.");
            rows = pdf.Days; noDate = pdf.NoDate;
        }
        else
        {
            try
            {
                using var wb = new XLWorkbook(file.OpenReadStream());
                var ws = wb.Worksheet(1);
                if (!ws.Cell(1, 1).GetString().Trim().Equals(CalendarHeads[0], StringComparison.OrdinalIgnoreCase))
                    return Stop("The first row must have the headings: " + string.Join(", ", CalendarHeads) + ".");
                foreach (var row in ws.RowsUsed().Where(r => r.RowNumber() > 1))
                {
                    var cell = row.Cell(1);
                    var name = row.Cell(2).GetString().Trim();
                    var state = row.Cell(3).GetString().Trim();
                    if (cell.IsEmpty() && name.Length == 0 && state.Length == 0) continue;
                    DateOnly date;
                    if (cell.DataType == XLDataType.DateTime) date = DateOnly.FromDateTime(cell.GetDateTime());
                    else if (!OrderImportService.ParseDate(cell.GetString().Trim(), out date)) { errors.Add($"row {row.RowNumber()}: date not understood"); continue; }
                    if (date.Year is < 2000 or > 2100) { errors.Add($"row {row.RowNumber()}: year {date.Year}"); continue; }
                    var open = state.Equals("Open", StringComparison.OrdinalIgnoreCase);
                    if (!open && state.Length > 0 && !state.Equals("Closed", StringComparison.OrdinalIgnoreCase)) { errors.Add($"row {row.RowNumber()}: type Closed or Open"); continue; }
                    if (!rows.TryAdd(date, (Cut(name, 100), !open))) errors.Add($"row {row.RowNumber()}: {date:dd-MM-yyyy} is in the file twice");
                }
            }
            catch (Exception) { return Stop("This file could not be read. Save it as an Excel .xlsx file and try again."); }
        }
        if (errors.Count > 0) return Stop($"Nothing was saved. {errors.Count} row(s) to correct: " + string.Join("; ", errors.Take(5)) + ".");
        if (rows.Count == 0) return Stop("The file has no dates.");
        var have = await _db.PlanHolidays.Where(h => h.Region == region).ToDictionaryAsync(h => h.Date);
        // a locked year is not touched: rows that say what is already there pass, anything else stops the upload
        var years = await YearsAsync(region);
        var blocked = rows.Where(r => PlanCalendarYear.IsLocked(years, r.Key.Year, Today)
            && (!have.TryGetValue(r.Key, out var h) || h.Closed != r.Value.Closed || h.Name != (r.Value.Name ?? h.Name))).Select(r => r.Key.Year).Distinct().OrderBy(y => y).ToList();
        if (blocked.Count > 0) return Stop($"Nothing was saved. The {string.Join(", ", blocked)} calendar is locked. Unlock the year first.");
        var added = 0; var changed = 0;
        foreach (var (date, value) in rows)
        {
            if (!have.TryGetValue(date, out var day))
            {
                _db.PlanHolidays.Add(new PlanHoliday { Region = region, Date = date, Name = value.Name ?? (value.Closed ? "Holiday" : "Working day"), Closed = value.Closed });
                added++;
                continue;
            }
            var newName = value.Name ?? day.Name;
            if (day.Name == newName && day.Closed == value.Closed) continue;
            day.Name = newName; day.Closed = value.Closed; changed++;
        }
        _audit.Record("LinePlan", region.ToString(), $"Calendar uploaded: {added} added, {changed} changed", "Update");
        await _db.SaveChangesAsync();
        this.Success($"Calendar uploaded: {added} date(s) added, {changed} changed, {rows.Count - added - changed} already the same." + (noDate.Count > 0 ? $" No date in the file for {string.Join(", ", noDate)}: add by hand when announced." : ""));
        return Back(line, "", region);
    }

    // ---------------------------------------------------------------- Excel: one sheet per line, headings of the planners' workbook
    private static readonly string[] Heads =
    {
        "Line", "CT", "Cust", "Prio", "Specification", "MIE PO", "D365 PO", "Model", "Description", "Fabric Qul", "Color", "Sw mn", "RE-W", "ETD", "week", "Date", "Confirmed", "EXW",
        "ACT ETD", "Qnty", "Tot mn", "Planned Effi %", "Eff%", "Marker ready date", "Cut", "Input", "Output", "Days", "Stock",
        "Fab", "Fab ETA", "Sewing Trims", "Sewing Trims ETA", "Zip", "Zip ETA", "Thread", "Thread ETA", "Packing Trims", "Packing Trims ETA", "Holidays", "Note", "BL Comments",
        "cut", "input", "output", "balance", "to be produced", "Backlog", "Status", "Stores Fab", "Acc", "AX", "Button", "Fixed ETD", "PP", "Size Set", "PP Meeting", "Alert",
    };

    [HttpGet("Export")]
    public async Task<IActionResult> Export(OrderBookRegion region, string? factory, bool oneSheet = false)
    {
        var lines = await _db.PlanLines.AsNoTracking().Where(l => l.Region == region).Include(l => l.Rows).AsSplitQuery().ToListAsync();
        if (!string.IsNullOrEmpty(factory)) lines = lines.Where(l => l.Factory == factory).ToList();
        var calendar = await CalendarAsync(region);
        var planColumns = await ColumnsAsync();
        var columns = planColumns.Where(c => PlanFormula.ChangeableName(c.Name) == null).ToList();
        var changed = planColumns.Where(c => PlanFormula.ChangeableName(c.Name) != null).ToList();
        var typed = columns.Where(c => c.Formula == null).ToList();
        // the added columns go where each was placed; "order" says which value feeds each heading
        var heads = Heads.ToList();
        var order = Enumerable.Range(0, Heads.Length).ToList();
        for (var k = 0; k < columns.Count; k++)
        {
            var place = columns[k].Place?.Replace("Sewing ETA", "Sewing Trims ETA").Replace("Packing ETA", "Packing Trims ETA");
            var at = PlanColumns.IndexIn(heads, place);
            heads.Insert(at, columns[k].Name); order.Insert(at, Heads.Length + k);
        }
        // MM: the MM sheet's order (DEL Confirm after the cargo date) and headings
        var mm = region == OrderBookRegion.International;
        if (mm)
        {
            var c = heads.IndexOf("Confirmed"); var oc = order[c];
            heads.RemoveAt(c); order.RemoveAt(c);
            var to = heads.IndexOf("ACT ETD") + 1;
            heads.Insert(to, "Confirmed"); order.Insert(to, oc);
        }
        using var wb = new XLWorkbook();
        // one sheet: every line below the other, with the factory first (line names repeat between factories)
        var shift = oneSheet ? 1 : 0;
        IXLWorksheet? ws = null;
        var n = 2;
        foreach (var line in lines.OrderBy(l => l.Factory).ThenBy(l => l.Name.Length).ThenBy(l => l.Name))
        {
            if (ws == null || !oneSheet)
            {
            var sheet = new string($"{line.Factory} {line.Name}".Where(c => !"[]:*?/\\".Contains(c)).ToArray());
            if (sheet.Length > 31) sheet = sheet[..31];
            var name = sheet; for (var i = 2; wb.Worksheets.Contains(name); i++) name = sheet[..Math.Min(sheet.Length, 28)] + " " + i;
            ws = wb.AddWorksheet(oneSheet ? "All lines" : name);
            if (oneSheet) ws.Cell(1, 1).Value = "Factory";
            for (var i = 0; i < heads.Count; i++) ws.Cell(1, i + 1 + shift).Value = Heads.Contains(heads[i]) ? PlanColumns.Label(heads[i], mm, line.Factory) : heads[i];
            var head = ws.Range(1, 1, 1, heads.Count + shift);
            head.Style.Font.Bold = true; head.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8ECF8"); head.Style.Alignment.WrapText = true;
            ws.SheetView.FreezeRows(1);
            n = 2;
            }
            var dates = LinePlanner.Schedule(line, line.Rows.Where(r => !r.Completed), calendar, Today);
            foreach (var r in line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq))
            {
                var d = dates[r.Id];
                var due = r.Etd?.AddDays(-line.DueBefore);
                var values = new object?[]
                {
                    line.Name, r.Ct, r.Cust, r.Prio, r.Specification, r.MiePo, r.D365Po, r.Model, r.Description, r.FabricQul, r.Color, r.Smv,
                    r.Etd is { } e ? LinePlanner.Week(e) : null, r.Etd, due is { } w ? LinePlanner.Week(w) : null, due, r.Confirmed, mm ? (PlanColumns.Cargo(line, r, d) is { } cw ? LinePlanner.Week(cw) : null) : r.Exw ?? "w" + LinePlanner.Week(d.Output.AddDays(line.ExFactoryAfter)), mm ? PlanColumns.Cargo(line, r, d) : PlanColumns.ActEtd(line, r, d),
                    r.Qty, Math.Round(r.Qty * r.Smv, 2), r.PlannedEff, r.Eff ?? line.Efficiency, d.MarkerReady, d.Cut, d.Input, d.Output, Math.Round(d.Days, 2), d.Stock,
                    r.Fab, r.FabEta, r.SewingTrims, r.SewingEta, r.Zip, r.ZipEta, r.Thread, r.ThreadEta, r.PackingTrims, r.PackingEta,
                    string.Join(", ", (d.ClosedDays ?? Array.Empty<DateOnly>()).Select(h => h.ToString("dd-MMM", CultureInfo.InvariantCulture))), r.Note, r.BlComments,
                    r.CutQty, r.InputQty, r.OutputQty, r.OutputQty - r.Qty, Math.Round(r.ToSew * r.Smv, 2), r.Backlog, r.SheetStatus, r.StoresFab, r.StoresAcc, r.Ax, r.Button, r.FixedEtd, r.Pp, r.SizeSet, r.PpMeeting,
                    d.Late ? "Late" : "On time",
                };
                var own = r.ExtraValues();
                var calc = PlanFormula.Row(line, r, d, typed, changed);
                foreach (var column in PlanFormula.Changeable) values[Array.IndexOf(Heads, column)] = calc[column];
                var all = values.Concat(columns.Select(x => x.Formula == null ? own.GetValueOrDefault(x.Id.ToString()) : PlanFormula.Value(x.Formula, calc))).ToArray();
                values = order.Select(i => all[i]).ToArray();
                int Col(string name) => heads.IndexOf(name) + 1 + shift;
                if (oneSheet) ws.Cell(n, 1).Value = line.Factory;
                for (var i = 0; i < values.Length; i++)
                {
                    var cell = ws.Cell(n, i + 1 + shift);
                    switch (values[i])
                    {
                        case null: break;
                        case DateOnly x: cell.Value = x.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd-mmm-yy"; break;
                        case int x: cell.Value = x; break;
                        case decimal x: cell.Value = x; break;
                        default: cell.Value = values[i]!.ToString(); break;
                    }
                }
                if (PlanTags.Colour(r.Tag) is { } colour) { ws.Cell(n, Col("MIE PO")).Style.Fill.BackgroundColor = XLColor.FromHtml(colour); ws.Cell(n, Col("Model")).Style.Fill.BackgroundColor = XLColor.FromHtml(colour); }
                ws.Cell(n, Col("Planned Effi %")).Style.NumberFormat.Format = "0%"; ws.Cell(n, Col("Eff%")).Style.NumberFormat.Format = "0%";
                n++;
            }
            if (!oneSheet) ws.Columns().AdjustToContents(1, Math.Max(1, n - 1), 6, 30);
        }
        if (oneSheet && ws != null)
        {
            ws.Range(1, 1, Math.Max(1, n - 1), heads.Count + shift).SetAutoFilter();
            ws.Columns().AdjustToContents(1, Math.Min(Math.Max(1, n - 1), 500), 6, 30);
        }
        if (!wb.Worksheets.Any()) wb.AddWorksheet("No lines");
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"PROD.PLAN-{(region == OrderBookRegion.SL ? "SL" : "MM")}{(oneSheet ? "-All-lines" : "")}-{Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.xlsx");
    }
}
