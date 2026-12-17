using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

/// <summary>A busy stretch of one line: one order, from its start to its output date.</summary>
public record CapJob(PlanRow Row, DateOnly Start, DateOnly End, bool Late);

/// <summary>One line on one day. Used is the part of the day taken by orders (0 to 1); Off is a day the factory does not work.</summary>
public record CapLineDay(PlanLine Line, bool Off, decimal Used, int CapacityPcs, List<CapJob> Jobs)
{
    public decimal Free => Off ? 0 : Math.Max(0, 1 - Used);
    public int FreePcs => (int)Math.Round(CapacityPcs * Free);
    public int UsedPcs => (int)Math.Round(CapacityPcs * Math.Min(1, Used));
}

public record CapDay(DateOnly Date, List<CapLineDay> Lines)
{
    public int CapacityPcs => Lines.Where(l => !l.Off).Sum(l => l.CapacityPcs);
    public int UsedPcs => Lines.Sum(l => l.UsedPcs);
    public int FreePcs => Lines.Sum(l => l.FreePcs);
    public int FreeLines => Lines.Count(l => !l.Off && l.Free >= 0.5m);
    public int Working => Lines.Count(l => !l.Off);
    public decimal Percent => CapacityPcs == 0 ? 0 : Math.Round(100m * UsedPcs / CapacityPcs, 0);
}

/// <summary>A run of days a line has nothing planned: capacity that could be sold.</summary>
public record CapGap(PlanLine Line, DateOnly From, DateOnly To, int WorkDays, int Pcs);

public class CapacityVm
{
    public OrderBookRegion Region { get; set; }
    public string? Factory { get; set; }
    public List<string> Factories { get; set; } = new();
    public DateOnly Today { get; set; }
    public DateOnly Month { get; set; }
    public DateOnly? Picked { get; set; }
    public decimal Smv { get; set; }
    public bool SmvTyped { get; set; }
    public List<CapDay> Days { get; set; } = new();
    public CapDay? Day { get; set; }
    public List<CapGap> Gaps { get; set; } = new();
    public int LineCount { get; set; }
}

/// <summary>
/// Capacity calendar: for each date, what each line could sew (operators × minutes × attendance × efficiency ÷ SMV),
/// how much of it the planned orders use, and how much is left. Dates come from the same schedule as the line plan.
/// </summary>
[Route("Capacity")]
public class CapacityController : AppController
{
    private readonly LineLoomDbContext _db;
    public CapacityController(LineLoomDbContext db) => _db = db;

    [HttpGet("{region}")]
    public async Task<IActionResult> Index(OrderBookRegion region, string? factory, string? month, string? date, decimal? smv)
    {
        var lines = await _db.PlanLines.AsNoTracking().Where(l => l.Region == region).Include(l => l.Rows).AsSplitQuery().ToListAsync();
        var calendar = await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == region).ToListAsync();
        var factories = lines.Select(l => l.Factory).Distinct().OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        var chosen = factory == "all" ? null : factories.FirstOrDefault(f => f == factory) ?? factories.FirstOrDefault();
        lines = lines.Where(l => (chosen == null || l.Factory == chosen)
                                 && !l.Name.StartsWith("Accessories", StringComparison.OrdinalIgnoreCase)
                                 && !l.Name.Contains("Sample", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(l => l.Factory).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var picked = DateOnly.TryParse(date, out var p) ? p : (DateOnly?)null;
        var first = DateOnly.TryParse(month + "-01", out var m) ? m : new DateOnly((picked ?? Today).Year, (picked ?? Today).Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var vm = new CapacityVm { Region = region, Factory = chosen, Factories = factories, Today = Today, Month = first, Picked = picked, LineCount = lines.Count };

        // the SMV that turns minutes into pieces: typed by the manager, else the average of what is planned
        var open = lines.SelectMany(l => l.Rows).Where(r => !r.Completed && r.Smv > 0 && r.ToSew > 0).ToList();
        var typical = open.Sum(r => r.ToSew) > 0 ? Math.Round(open.Sum(r => r.Smv * r.ToSew) / open.Sum(r => r.ToSew), 1) : 0m;
        vm.SmvTyped = smv is > 0;
        vm.Smv = smv is > 0 ? smv.Value : typical;

        var jobs = new Dictionary<Guid, List<CapJob>>();
        foreach (var line in lines)
        {
            var rows = line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq).ToList();
            var dates = LinePlanner.Schedule(line, rows, calendar, Today);
            var at = line.FreeFrom is { } f && f > Today ? f : Today;
            var list = new List<CapJob>();
            foreach (var r in rows)
            {
                var d = dates[r.Id];
                if (r.StartAt is { } from) at = DateOnly.FromDateTime(from);
                list.Add(new CapJob(r, at, d.Output, d.Late));
                at = d.Output;
            }
            jobs[line.Id] = list;
        }

        bool Off(PlanLine line, DateOnly day)
        {
            var mark = calendar.FirstOrDefault(h => h.Date == day);
            if (day.DayOfWeek == DayOfWeek.Sunday) return mark == null || mark.Closed;
            return mark is { Closed: true };
        }

        CapLineDay Make(PlanLine line, DateOnly day)
        {
            var cap = vm.Smv > 0 ? (int)Math.Round(line.Minutes * line.Operators * line.Attendance * line.Efficiency / vm.Smv) : 0;
            if (day < Today) return new CapLineDay(line, true, 0, cap, new());
            if (Off(line, day)) return new CapLineDay(line, true, 0, cap, new());
            var from = day.ToDateTime(TimeOnly.MinValue);
            var to = from.AddDays(1);
            decimal used = 0;
            var on = new List<CapJob>();
            foreach (var j in jobs[line.Id])
            {
                var s = j.Start.ToDateTime(TimeOnly.MinValue);
                var e = j.End.ToDateTime(TimeOnly.MinValue);
                var overlap = (decimal)(Math.Min(e.Ticks, to.Ticks) - Math.Max(s.Ticks, from.Ticks)) / TimeSpan.TicksPerDay;
                if (overlap > 0) { used += overlap; on.Add(j); }
            }
            return new CapLineDay(line, false, used, cap, on);
        }

        for (var day = first; day <= last; day = day.AddDays(1))
            vm.Days.Add(new CapDay(day, lines.Select(l => Make(l, day)).ToList()));
        if (picked is { } pk) vm.Day = pk >= first && pk <= last ? vm.Days.First(d => d.Date == pk) : new CapDay(pk, lines.Select(l => Make(l, pk)).ToList());

        // unused stretches in the next 60 days: days a line is open and nothing is planned
        var horizon = Today.AddDays(60);
        foreach (var line in lines)
        {
            DateOnly? from = null; var work = 0; var pcs = 0; DateOnly prev = Today;
            void Close()
            {
                if (from != null && work > 0) vm.Gaps.Add(new CapGap(line, from.Value, prev, work, pcs));
                from = null; work = 0; pcs = 0;
            }
            for (var day = Today; day <= horizon; day = day.AddDays(1))
            {
                var d = Make(line, day);
                if (!d.Off && d.Free >= 0.5m) { from ??= day; work++; pcs += d.FreePcs; prev = day; }
                else if (!d.Off) Close();
            }
            Close();
        }
        vm.Gaps = vm.Gaps.OrderByDescending(g => g.Pcs).ToList();
        return View("Index", vm);
    }
}
