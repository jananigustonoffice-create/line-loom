using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public record DashOrder(PlanLine Line, PlanRow Row, PlanDates Dates)
{
    public int DaysLate => Row.Etd is { } etd ? Math.Max(0, Dates.Stock.DayNumber - etd.DayNumber) : 0;
}

public record DashLine(PlanLine Line, List<DashOrder> Orders, DateOnly? Until)
{
    /// <summary>The accessory list is not a sewing line: it is left out of load and "free first".</summary>
    public bool Sewing => !Line.Name.StartsWith("Accessories", StringComparison.OrdinalIgnoreCase);
    public int Pcs => Orders.Sum(o => o.Row.ToSew);
    public int Late => Orders.Count(o => o.Dates.Late);
    public int Days(DateOnly today) => Until is { } u ? Math.Max(0, u.DayNumber - today.DayNumber) : 0;
}

/// <summary>One order card of the cut plan; the line is named only where several lines are listed together.</summary>
public record CutPo(PlanRow Row, PlanDates? Dates, PlanLine Line, string? LineName = null, string? LineUrl = null);

public class PlanDashboardVm
{
    public OrderBookRegion Region { get; set; }
    public string? Factory { get; set; }
    public List<string> Factories { get; set; } = new();
    public List<DashLine> Lines { get; set; } = new();
    public DateOnly Today { get; set; }
    public List<PlanHoliday> Holidays { get; set; } = new();
}

/// <summary>Planning figures of one factory (or the whole SL / MM plan), worked out from the line plan.</summary>
[Route("PlanDashboard")]
public class PlanDashboardController : AppController
{
    private readonly LineLoomDbContext _db;
    public PlanDashboardController(LineLoomDbContext db) => _db = db;


    [HttpGet("{region}")]
    public async Task<IActionResult> Index(OrderBookRegion region, string? factory) => View("Index", await LoadAsync(region, factory));

    /// <summary>Cut plan of one factory (or all): what to cut, line by line and date by date.</summary>
    [HttpGet("~/CutDashboard/{region}")]
    public async Task<IActionResult> Cut(OrderBookRegion region, string? factory) => View("Cut", await LoadAsync(region, factory));

    private async Task<PlanDashboardVm> LoadAsync(OrderBookRegion region, string? factory)
    {
        var lines = await _db.PlanLines.AsNoTracking().Where(l => l.Region == region).Include(l => l.Rows).AsSplitQuery().ToListAsync();
        var calendar = await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == region).ToListAsync();
        var factories = lines.Select(l => l.Factory).Distinct().OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        // opens on a factory; "all" is the whole SL or MM plan
        var chosen = factory == "all" ? null : factories.FirstOrDefault(f => f == factory) ?? factories.FirstOrDefault();
        var vm = new PlanDashboardVm { Region = region, Factory = chosen, Factories = factories, Today = Today, Holidays = calendar };
        foreach (var line in lines.Where(l => chosen == null || l.Factory == chosen))
        {
            var open = line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq).ToList();
            var dates = LinePlanner.Schedule(line, open, calendar, Today);
            vm.Lines.Add(new DashLine(line, open.Select(r => new DashOrder(line, r, dates[r.Id])).ToList(), dates.Count > 0 ? dates.Values.Max(d => d.Output) : null));
        }
        return vm;
    }
}
