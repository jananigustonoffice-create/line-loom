using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

// ====================================================================== GH-01 / GH-02 dashboards
public record FilterCombo(Guid B, string S, string P);

public class DashboardVm
{
    /// <summary>Buyer / style / PO combinations of the user's active orders; the page narrows the Style and PO suggestions from these as filters change.</summary>
    public List<FilterCombo> Combos { get; set; } = new();
    public string Kind { get; set; } = "Planner";
    public List<DashPanel> Panels { get; set; } = new();
    public List<DashKpi> Kpis { get; set; } = new();
    public List<MasterAttribute> Buyers { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    public List<string> Seasons { get; set; } = new();
    public DashFilter F { get; set; } = new(null, null, null);
    public Guid? Buyer => F.Buyer;
    public string? Style => F.Style;
    public string? Po => F.Po;
}

public class DashboardsController : AppController
{
    private readonly InsightsService _insights;
    private readonly LineLoomDbContext _db;
    private readonly PlanningService _plan;
    public DashboardsController(InsightsService insights, LineLoomDbContext db, PlanningService plan) { _insights = insights; _db = db; _plan = plan; }

    private async Task<(List<DashPanel> Panels, List<DashKpi> Kpis)> PanelsAsync(string kind, DashFilter f)
        => kind == "Planner" ? await _insights.PlannerAsync(f, await _plan.WeekUtilisationAsync()) : await _insights.MerchandiserAsync(f);

    private async Task<DashboardVm> Build(string kind, DashFilter f)
    {
        var (panels, kpis) = await PanelsAsync(kind, f);
        return new DashboardVm
        {
            Kind = kind, F = f, Panels = panels, Kpis = kpis,
            Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).ToListAsync(),
            Factories = await ScopedFactories(_db).OrderBy(x => x.Name).ToListAsync(),
            Seasons = (await ScopedOrders(_db).Where(o => o.Status == OrderStatus.Active && o.Season != null && o.Season != "").Select(o => o.Season!).Distinct().ToListAsync()).OrderBy(x => x).ToList(),
        };
    }

    private static DashFilter Filter(Guid? buyer, string? style, string? po, string? factory, string? season, DateOnly? from, DateOnly? to) => new(buyer, style, po, factory, season, from, to);

    public async Task<IActionResult> Planner(Guid? buyer, string? style, string? po, string? factory, string? season, DateOnly? from, DateOnly? to)
        => View("Dashboard", await Build("Planner", Filter(buyer, style, po, factory, season, from, to)));
    public async Task<IActionResult> Merchandiser(Guid? buyer, string? style, string? po, string? factory, string? season, DateOnly? from, DateOnly? to)
        => View("Dashboard", await Build("Merchandiser", Filter(buyer, style, po, factory, season, from, to)));

    /// <summary>"⇪" on a dashboard panel: that panel's rows (same filters) as an Excel sheet.</summary>
    public async Task<IActionResult> Export(string kind, int panel, Guid? buyer, string? style, string? po, string? factory, string? season, DateOnly? from, DateOnly? to)
    {
        var (panels, _) = await PanelsAsync(kind == "Planner" ? "Planner" : "Merchandiser", Filter(buyer, style, po, factory, season, from, to));
        if (panel < 0 || panel >= panels.Count) return NotFound();
        var p = panels[panel];
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Sheet1");
        for (var i = 0; i < p.Columns.Length; i++) ws.Cell(1, i + 1).Value = p.Columns[i];
        ws.Range(1, 1, 1, p.Columns.Length).Style.Font.Bold = true;
        for (var r = 0; r < p.Rows.Count; r++) for (var c = 0; c < p.Rows[r].Cells.Length; c++) ws.Cell(r + 2, c + 1).Value = p.Rows[r].Cells[c];
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        var name = System.Text.RegularExpressions.Regex.Replace(p.Title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}.xlsx");
    }

    /// <summary>Management dashboard: delivery outlook, capacity vs load, efficiency, factory scorecard and a ranked list of decisions.</summary>
    public async Task<IActionResult> Management([FromServices] ManagementService mgmt, Guid? factory, int weeks = 8)
    {
        weeks = weeks is 4 or 8 or 12 ? weeks : 8;
        ViewBag.Factory = factory; ViewBag.Weeks = weeks;
        ViewBag.Factories = await ScopedFactories(_db).OrderBy(f => f.Name).ToListAsync();
        return View(await mgmt.BuildAsync(factory, weeks));
    }
}

// ====================================================================== OU-01…OU-06 reports
public class ReportsVm
{
    public string Report { get; set; } = "Line Loading";
    public ReportFilter F { get; set; } = new();
    public ReportResult? Result { get; set; }
    public PagedResult<string[]> Page { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    public List<MasterAttribute> Buyers { get; set; } = new();
    public List<MasterAttribute> ProductTypes { get; set; } = new();
    public List<TnaStepLibrary> Steps { get; set; } = new();
    public List<OrderHeader> TnaOrders { get; set; } = new();
}

public class ReportsController : AppController
{
    private readonly ReportService _reports;
    private readonly LineLoomDbContext _db;
    public ReportsController(ReportService reports, LineLoomDbContext db) { _reports = reports; _db = db; }

    private static ReportFilter Filter(Guid? factory, Guid? buyer, DateOnly? from, DateOnly? to, Guid? order, string? style, string? po, string? color, Guid? productType, Guid? step, string? status, DateOnly? snapshotDate)
        => new(factory, buyer, from, to, order, style, po, color, productType, step, status, snapshotDate);

    public async Task<IActionResult> Index(string report = "Line Loading", Guid? factory = null, Guid? buyer = null, DateOnly? from = null, DateOnly? to = null, Guid? order = null,
        string? style = null, string? po = null, string? color = null, Guid? productType = null, Guid? step = null, string? status = null, DateOnly? snapshotDate = null, int page = 1, int pageSize = 20)
    {
        if (!ReportService.Reports.Any(r => r.Name == report)) report = "Line Loading";
        var f = Filter(factory, buyer, from ?? Today, to ?? Today.AddDays(13), order, style, po, color, productType, step, status, snapshotDate ?? Today);
        var result = await _reports.RunAsync(report, f);
        return View(new ReportsVm
        {
            Report = report, F = f, Result = result,
            Page = result.Rows.ToList().ToPaged(page, pageSize),
            Factories = await ScopedFactories(_db).OrderBy(x => x.Name).ToListAsync(),
            Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).ToListAsync(),
            ProductTypes = await _db.Attributes.Where(a => a.Type == "PRODUCT_TYPE").OrderBy(a => a.Name).ToListAsync(),
            Steps = await _db.TnaStepLibrary.OrderBy(s => s.Name).ToListAsync(),
            TnaOrders = await ScopedOrders(_db).Where(o => o.TnaSteps.Any()).OrderBy(o => o.OrderKey).Take(500).ToListAsync(),
        });
    }

    public async Task<IActionResult> Download(string report = "Line Loading", Guid? factory = null, Guid? buyer = null, DateOnly? from = null, DateOnly? to = null, Guid? order = null,
        string? style = null, string? po = null, string? color = null, Guid? productType = null, Guid? step = null, string? status = null, DateOnly? snapshotDate = null)
    {
        var f = Filter(factory, buyer, from ?? Today, to ?? Today.AddDays(13), order, style, po, color, productType, step, status, snapshotDate ?? Today);
        var r = await _reports.RunAsync(report, f);
        if (r.Rows.Count == 0) { this.Fail("There is nothing to download for these filters."); return RedirectToAction(nameof(Index), new { report }); }
        return File(ReportService.ToWorkbook(report, r), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{report.Replace(' ', '-').ToLowerInvariant()}-{Today:yyyyMMdd}.xlsx");
    }

    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> TakeSnapshot()
    {
        var n = await _reports.TakeSnapshotAsync();
        this.Success($"Snapshot stored for {Today:dd-MM-yyyy}: {n:N0} line-loading rows.");
        return RedirectToAction(nameof(Index), new { report = "Line Loading Snapshot" });
    }
}

// ====================================================================== OU-07 / OU-08 analytics
public class AnalyticsVm
{
    public string Tab { get; set; } = "KPIS";
    public DateOnly Date { get; set; }
    public Guid? Factory { get; set; }
    public List<Factory> Factories { get; set; } = new();
    public KpiResult? Kpi { get; set; }
}

public class AnalyticsController : AppController
{
    private readonly ReportService _reports;
    private readonly LineLoomDbContext _db;
    public AnalyticsController(ReportService reports, LineLoomDbContext db) { _reports = reports; _db = db; }

    public async Task<IActionResult> Index(string tab = "KPIS", DateOnly? date = null, Guid? factory = null)
        => View(new AnalyticsVm
        {
            Tab = tab == "DASHBOARD" ? "DASHBOARD" : "KPIS", Date = date ?? Today, Factory = factory,
            Factories = await ScopedFactories(_db).OrderBy(f => f.Name).ToListAsync(),
            Kpi = tab == "DASHBOARD" ? null : await _reports.KpisAsync(date ?? Today, factory),
        });
}

// ====================================================================== OR-11 process boards (placeholder, as in the prototype)
public class ProcessBoardsController : AppController
{
    private readonly LineLoomDbContext _db;
    public ProcessBoardsController(LineLoomDbContext db) => _db = db;

    /// <summary>OR-11 process boards: capacity board, planning board (drag process strips) and order view, derived from the sewing plan.</summary>
    public async Task<IActionResult> Index(string tab = "CAPACITY BOARD", string? process = null)
    {
        ViewBag.Tab = tab; ViewBag.Process = process;
        ViewBag.CanEdit = Me.Has("*") || Me.Has(Permissions.PlanningEdit);
        ViewBag.Factories = await ScopedFactories(_db).OrderBy(f => f.Name).Select(f => new { id = f.Id, name = f.Name }).ToListAsync();
        ViewBag.Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).Select(a => new { id = a.Id, name = a.Name }).ToListAsync();
        return View();
    }
}

// ====================================================================== G-10 copilot API
[ApiController, ApiErrors, Route("api/v1/copilot")]
public class CopilotApiController : ControllerBase
{
    private readonly CopilotService _copilot;
    public CopilotApiController(CopilotService copilot) => _copilot = copilot;
    public record AskBody(string Question);

    [HttpGet("suggestions")] public IActionResult Suggestions() => Ok(CopilotService.Suggested);

    [HttpPost("ask")]
    public async Task<IActionResult> Ask([FromBody] AskBody b)
    {
        if (string.IsNullOrWhiteSpace(b.Question) || b.Question.Length > 500) return BadRequest(new { code = "VALIDATION", message = "Ask a question of up to 500 characters." });
        return Ok(await _copilot.AskAsync(b.Question));
    }
}
