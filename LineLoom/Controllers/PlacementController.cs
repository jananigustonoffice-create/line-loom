using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

/// <summary>What one line would do with the new order, put at the end of its plan.</summary>
public record PlacementOption(PlanLine Line, DateOnly Start, DateOnly Finish, DateOnly Stock, int? DaysToSpare, decimal SewDays,
    decimal Efficiency, bool EfficiencyFromCategory, int Experience, int OpenOrders, int LateNow, int WeeksBooked, int CategoryPcs)
{
    public bool OnTime => DaysToSpare is null or >= 0;
}

/// <summary>
/// How well a line does the category, out of 100. On time comes from completed orders with ETD and ACT ETD
/// (<see cref="Judged"/> of them); without any, from the orders on the line now that are not late.
/// </summary>
public record LinePerformance(int Score, int OnTimePercent, int Judged, int SameModel);

/// <summary>
/// The new order put higher in a line's queue: where, when it is then in stock, the orders that become late because of it,
/// and how many already late orders get later.
/// </summary>
public record PlacementMoveUp(int Position, PlanRow Before, DateOnly Stock, List<PlanRow> NewlyLate, int LaterStill);

/// <summary>Sundays to work (from the next one) so that the order meets its ETD on the line.</summary>
public record PlacementSundays(List<DateOnly> Days, DateOnly Stock);

/// <summary>One line the manager can choose: its performance, whether it has capacity, and if not, the ways out on this line.</summary>
public record LineChoice(PlacementOption Option, LinePerformance Performance)
{
    public PlacementMoveUp? MoveUp { get; init; }
    public PlacementSundays? Sundays { get; init; }
    /// <summary>Pieces this line can still finish by the ETD, and the line that can take the rest.</summary>
    public int Fits { get; init; }
    public PlacementOption? RestOn { get; init; }
}

/// <summary>
/// Partial shipment for an order no line can finish by its ETD: what fits goes on time, the rest needs a later date from the buyer.
/// </summary>
public record PlacementPartial(PlacementOption FirstLine, int FirstQty, DateOnly FirstStock, PlacementOption RestLine, int RestQty, DateOnly RestStock, int DaysLater);

/// <summary>One line's share of a split order.</summary>
public record PlacementPart(PlacementOption Line, int Qty, DateOnly Start, DateOnly Finish, DateOnly Stock);

public class PlacementVm
{
    public OrderBookRegion Region { get; set; }
    public List<string> Categories { get; set; } = new();
    public string? Category { get; set; }
    public string? Model { get; set; }
    public int? Qty { get; set; }
    public decimal? Smv { get; set; }
    public DateOnly? Etd { get; set; }
    public bool Asked { get; set; }
    public string? Problem { get; set; }
    /// <summary>The usual Sw mn of the category, and whether it was used because none was typed.</summary>
    public decimal? TypicalSmv { get; set; }
    public bool UsedTypicalSmv { get; set; }
    /// <summary>Lines that run the category (all sewing lines when none does), the best performance first.</summary>
    public List<LineChoice> Choices { get; set; } = new();
    /// <summary>Lines that never ran the category but have capacity for the order.</summary>
    public List<LineChoice> NewWithCapacity { get; set; } = new();
    /// <summary>The order shared over up to 3 lines; empty when that would not finish sooner than one line.</summary>
    public List<PlacementPart> Split { get; set; } = new();
    /// <summary>The suggestion when no line has capacity: ship part on time, ask the buyer for a later ETD for the rest.</summary>
    public PlacementPartial? Partial { get; set; }
}

/// <summary>"Where to place an order": the best performing lines, whether each has capacity, and what to do if not. Read only.</summary>
[Route("Placement")]
public class PlacementController : AppController
{
    private readonly LineLoomDbContext _db;
    public PlacementController(LineLoomDbContext db) => _db = db;

    [HttpGet("{region}")]
    public async Task<IActionResult> Index(OrderBookRegion region, string? category, int? qty, decimal? smv, DateOnly? etd, string? model = null)
    {
        var lines = await _db.PlanLines.AsNoTracking().Where(l => l.Region == region).Include(l => l.Rows).AsSplitQuery().ToListAsync();
        var vm = new PlacementVm
        {
            Region = region, Category = category?.Trim(), Model = model?.Trim(), Qty = qty, Smv = smv, Etd = etd,
            Asked = qty != null || smv != null,
            Categories = lines.SelectMany(l => l.Rows).Select(r => r.Description?.Trim().ToUpperInvariant()).Where(d => !string.IsNullOrEmpty(d)).Select(d => d!).Distinct().OrderBy(d => d).ToList(),
        };
        var asked = !string.IsNullOrEmpty(vm.Category);
        if (!asked && !vm.Asked) return View("Index", vm);
        if (asked)
        {
            var minutes = lines.SelectMany(l => l.Rows).Where(r => r.Smv > 0 && Same(r, vm.Category!)).Select(r => r.Smv).OrderBy(x => x).ToList();
            if (minutes.Count > 0) vm.TypicalSmv = Math.Round(minutes[minutes.Count / 2], 2);
        }
        if (vm.Asked)
        {
            if (smv == null && vm.TypicalSmv != null) { smv = vm.Smv = vm.TypicalSmv; vm.UsedTypicalSmv = true; }
            if (qty is not (> 0 and <= 1_000_000) || smv is not (> 0 and <= 10_000)) { vm.Problem = "Type the quantity and Sw mn (both more than zero)."; return View("Index", vm); }
        }
        var calendar = await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == region).ToListAsync();
        // before a quantity is typed the lines are still listed, with the date each one is free
        var options = Rank(lines, calendar, vm.Category, vm.Asked ? qty!.Value : 1, vm.Asked ? smv!.Value : 1, vm.Asked ? etd : null, Today);
        var performance = Performance(options, vm.Category, vm.Model);
        var all = options.Select(o => new LineChoice(o, performance[o.Line.Id]))
            .OrderByDescending(c => c.Performance.Score).ThenByDescending(c => c.Option.CategoryPcs).ThenBy(c => c.Option.Finish).ToList();
        var known = all.Where(c => c.Option.Experience > 0).ToList();
        vm.Choices = known.Count > 0 ? known : all;
        if (!vm.Asked) return View("Index", vm);

        vm.NewWithCapacity = all.Where(c => known.Count > 0 && c.Option.Experience == 0 && c.Option.OnTime).OrderBy(c => c.Option.Stock).Take(3).ToList();
        if (etd is { } due)
        {
            // the ways out are worked out for the best five; the rest of a part order goes to the best other line that can finish it
            for (var i = 0; i < Math.Min(5, vm.Choices.Count); i++)
            {
                var c = vm.Choices[i];
                if (c.Option.OnTime) continue;
                var fits = Fits(c.Option, calendar, qty!.Value, smv!.Value, due, Today);
                var rest = fits > 0 && fits < qty.Value
                    ? vm.Choices.Concat(vm.NewWithCapacity).Select(x => x.Option).FirstOrDefault(o => o.Line.Id != c.Option.Line.Id && AtEnd(o, calendar, qty.Value - fits, smv.Value, due, Today).Stock <= due)
                    : null;
                vm.Choices[i] = c with
                {
                    MoveUp = MoveUp(c.Option, calendar, qty.Value, smv!.Value, due, Today),
                    Sundays = Sundays(c.Option, calendar, qty.Value, smv.Value, due, Today),
                    Fits = fits, RestOn = rest,
                };
            }
            if (!vm.Choices.Any(c => c.Option.OnTime))
            {
                vm.Split = Share(options, calendar, qty!.Value, smv!.Value, due, Today);
                vm.Partial = Partial(vm.Choices, all, options, calendar, qty.Value, smv.Value, due, Today);
            }
        }
        return View("Index", vm);
    }

    /// <summary>
    /// The most pieces any of the best lines can have in stock by the ETD go first (at least a tenth of the order, or it is not worth a partial shipment);
    /// the rest goes where it is ready soonest, which is the date to ask the buyer for. Null when nothing useful fits on time.
    /// </summary>
    public static PlacementPartial? Partial(IReadOnlyList<LineChoice> choices, IReadOnlyList<LineChoice> all, IReadOnlyList<PlacementOption> options, IReadOnlyCollection<PlanHoliday> calendar, int qty, decimal smv, DateOnly etd, DateOnly today)
    {
        var first = choices.Take(8).Select(c => (Choice: c, Fits: Fits(c.Option, calendar, qty, smv, etd, today)))
            .Where(x => x.Fits >= Math.Max(1, qty / 10) && x.Fits < qty)
            .OrderByDescending(x => x.Fits).ThenByDescending(x => x.Choice.Performance.Score).Cast<(LineChoice Choice, int Fits)?>().FirstOrDefault();
        if (first is not { } f) return null;
        var rest = qty - f.Fits;
        var score = all.ToDictionary(c => c.Option.Line.Id, c => c.Performance.Score);
        var place = options.Select(o => (Option: o, Stock: o.Line.Id == f.Choice.Option.Line.Id ? o.Stock : AtEnd(o, calendar, rest, smv, etd, today).Stock))
            .OrderBy(x => x.Stock).ThenByDescending(x => score.GetValueOrDefault(x.Option.Line.Id)).First();
        var firstStock = AtEnd(f.Choice.Option, calendar, f.Fits, smv, etd, today).Stock;
        return new PlacementPartial(f.Choice.Option, f.Fits, firstStock, place.Option, rest, place.Stock, Math.Max(0, place.Stock.DayNumber - etd.DayNumber));
    }

    private static bool Same(PlanRow r, string category) => string.Equals(r.Description?.Trim(), category, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Out of 100: pieces of the category 40, efficiency on it 30 (nothing for a line that never ran it), on time 30.
    /// With no category chosen, efficiency and on time are scaled up to 100.
    /// </summary>
    public static Dictionary<Guid, LinePerformance> Performance(IReadOnlyList<PlacementOption> options, string? category, string? model)
    {
        var asked = !string.IsNullOrEmpty(category);
        var mostPcs = options.Select(o => o.CategoryPcs).DefaultIfEmpty(0).Max();
        var bestEff = options.Where(o => !asked || o.Experience > 0).Select(o => o.Efficiency).DefaultIfEmpty(0).Max();
        return options.ToDictionary(o => o.Line.Id, o =>
        {
            var judged = o.Line.Rows.Where(r => r.Completed && r.Etd != null && r.ActEtd != null).ToList();
            var onTime = judged.Count > 0 ? (decimal)judged.Count(r => r.ActEtd <= r.Etd) / judged.Count
                : o.OpenOrders > 0 ? (decimal)(o.OpenOrders - o.LateNow) / o.OpenOrders : 1;
            var experience = mostPcs > 0 ? 40m * o.CategoryPcs / mostPcs : 0;
            var efficiency = bestEff > 0 && (!asked || o.Experience > 0) ? 30m * Math.Min(1, o.Efficiency / bestEff) : 0;
            var score = asked ? experience + efficiency + 30 * onTime : (efficiency + 30 * onTime) * 100 / 60;
            var sameModel = string.IsNullOrEmpty(model) ? 0
                : o.Line.Rows.Count(r => string.Equals(r.Model.Trim(), model, StringComparison.OrdinalIgnoreCase) && (!asked || Same(r, category!)));
            return new LinePerformance((int)Math.Round(score), (int)Math.Round(onTime * 100), judged.Count, sameModel);
        });
    }

    private static PlanDates AtEnd(PlacementOption o, IReadOnlyCollection<PlanHoliday> calendar, int qty, decimal smv, DateOnly etd, DateOnly today)
    {
        var open = o.Line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq).ToList();
        var trial = new PlanRow { Seq = open.Count == 0 ? 1 : open.Max(r => r.Seq) + 1, Qty = qty, Smv = smv, Etd = etd, Eff = o.Efficiency };
        return LinePlanner.Schedule(o.Line, open.Append(trial), calendar, today)[trial.Id];
    }

    /// <summary>The most pieces of the order that the line can still have in stock by the ETD.</summary>
    public static int Fits(PlacementOption o, IReadOnlyCollection<PlanHoliday> calendar, int qty, decimal smv, DateOnly etd, DateOnly today)
    {
        int low = 0, high = qty;
        while (low < high)
        {
            var middle = low + (high - low + 1) / 2;
            if (AtEnd(o, calendar, middle, smv, etd, today).Stock <= etd) low = middle; else high = middle - 1;
        }
        return low;
    }

    /// <summary>The fewest Sundays (at most 12, from the next one) that bring the order in time; null when they cannot.</summary>
    public static PlacementSundays? Sundays(PlacementOption o, IReadOnlyCollection<PlanHoliday> calendar, int qty, decimal smv, DateOnly etd, DateOnly today)
    {
        var open = calendar.Where(h => !h.Closed).Select(h => h.Date).ToHashSet();
        var free = new List<DateOnly>();
        for (var d = today.AddDays(1); d < etd && free.Count < 12; d = d.AddDays(1))
            if (d.DayOfWeek == DayOfWeek.Sunday && !open.Contains(d)) free.Add(d);
        for (var count = 1; count <= free.Count; count++)
        {
            var worked = free.Take(count).ToList();
            var marked = calendar.Where(h => !worked.Contains(h.Date)).Concat(worked.Select(d => new PlanHoliday { Date = d, Closed = false })).ToList();
            var dates = AtEnd(o, marked, qty, smv, etd, today);
            if (dates.Stock <= etd) return new PlacementSundays(worked, dates.Stock);
        }
        return null;
    }

    /// <summary>
    /// The lowest place in the queue from which the new order still meets its ETD, so that as few orders as possible move.
    /// Orders already being sewn stay ahead of it. Null when no place is early enough.
    /// </summary>
    public static PlacementMoveUp? MoveUp(PlacementOption option, IReadOnlyCollection<PlanHoliday> calendar, int qty, decimal smv, DateOnly etd, DateOnly today)
    {
        var open = option.Line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq).ToList();
        var running = open.FindLastIndex(r => r.OutputQty > 0) + 1;
        var before = LinePlanner.Schedule(option.Line, open, calendar, today);
        for (var at = open.Count - 1; at >= running; at--)
        {
            // same number as the order it goes in front of: the sort keeps the list order, so it comes first
            var trial = new PlanRow { Seq = open[at].Seq, Qty = qty, Smv = smv, Etd = etd, Eff = option.Efficiency };
            var rows = open.ToList();
            rows.Insert(at, trial);
            var dates = LinePlanner.Schedule(option.Line, rows, calendar, today);
            if (dates[trial.Id].Stock > etd) continue;
            return new PlacementMoveUp(at + 1, open[at], dates[trial.Id].Stock, open.Where(r => dates[r.Id].Late && !before[r.Id].Late).ToList(),
                open.Count(r => before[r.Id].Late && dates[r.Id].Stock > before[r.Id].Stock));
        }
        return null;
    }

    /// <summary>
    /// Shares the quantity over at most <paramref name="most"/> lines so that the last part is in stock as early as possible:
    /// the earliest date on which the lines together can take the whole order. A line that cannot take a tenth of the order by then is not used.
    /// </summary>
    public static List<PlacementPart> Share(IReadOnlyList<PlacementOption> options, IReadOnlyCollection<PlanHoliday> calendar, int qty, decimal smv, DateOnly? etd, DateOnly today, int most = 3)
    {
        if (options.Count < 2 || qty < 2) return new();
        var smallest = Math.Max(1, qty / 10);
        var open = options.ToDictionary(o => o.Line.Id, o => o.Line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq).ToList());

        PlanDates Try(PlacementOption o, int pieces)
        {
            var rows = open[o.Line.Id];
            var trial = new PlanRow { Seq = rows.Count == 0 ? 1 : rows.Max(r => r.Seq) + 1, Qty = pieces, Smv = smv, Etd = etd, Eff = o.Efficiency };
            return LinePlanner.Schedule(o.Line, rows.Append(trial), calendar, today)[trial.Id];
        }

        // the most pieces a line can have in stock by that date
        int Room(PlacementOption o, DateOnly by)
        {
            if (Try(o, smallest).Stock > by) return 0;
            int low = smallest, high = qty;
            while (low < high)
            {
                var middle = low + (high - low + 1) / 2;
                if (Try(o, middle).Stock <= by) low = middle; else high = middle - 1;
            }
            return low;
        }

        List<(PlacementOption Line, int Room)> Take(DateOnly by) => options.Select(o => (o, Room: Room(o, by))).Where(x => x.Room > 0)
            .OrderByDescending(x => x.Room).ThenByDescending(x => x.o.Experience).Take(most).ToList();

        var single = options.Min(o => o.Stock);
        int from = today.DayNumber, to = single.DayNumber;
        while (from < to)
        {
            var middle = from + (to - from) / 2;
            if (Take(DateOnly.FromDayNumber(middle)).Sum(x => (long)x.Room) >= qty) to = middle; else from = middle + 1;
        }
        // worth splitting only when it is sooner than giving everything to one line
        if (from >= single.DayNumber) return new();
        var chosen = Take(DateOnly.FromDayNumber(from));
        var total = chosen.Sum(x => (long)x.Room);
        // in proportion to what each can take; the pieces lost to rounding go where there is room
        var shares = chosen.Select(x => (int)(x.Room * (long)qty / total)).ToList();
        var left = qty - shares.Sum();
        for (var i = 0; i < chosen.Count && left > 0; i++)
        {
            var more = Math.Min(left, chosen[i].Room - shares[i]);
            shares[i] += more; left -= more;
        }
        return chosen.Select((x, i) =>
        {
            var d = Try(x.Line, shares[i]);
            return new PlacementPart(x.Line, shares[i], d.Input.AddDays(x.Line.Line.InputBefore), d.Output, d.Stock);
        }).Where(p => p.Qty > 0).ToList();
    }

    /// <summary>The accessory list and the sample room are not places for a bulk order.</summary>
    private static bool Sewing(PlanLine l) => !l.Name.StartsWith("Accessories", StringComparison.OrdinalIgnoreCase) && !l.Name.Contains("Sample", StringComparison.OrdinalIgnoreCase);

    /// <summary>On time first; of those, lines that made the category (only when there is an ETD to meet); then the earliest finish.</summary>
    public static List<PlacementOption> Rank(IEnumerable<PlanLine> lines, IReadOnlyCollection<PlanHoliday> calendar, string? category, int qty, decimal smv, DateOnly? etd, DateOnly today)
    {
        var result = new List<PlacementOption>();
        foreach (var line in lines.Where(Sewing))
        {
            var open = line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq).ToList();
            var same = string.IsNullOrEmpty(category) ? new List<PlanRow>()
                : line.Rows.Where(r => Same(r, category)).ToList();
            // the efficiency the line's orders of this category were planned at, otherwise the line's own figure
            var known = same.Where(r => r.Eff is > 0).Select(r => r.Eff!.Value).ToList();
            var eff = known.Count > 0 ? Math.Round(known.Average(), 4) : line.Efficiency;
            var trial = new PlanRow { Seq = open.Count == 0 ? 1 : open.Max(r => r.Seq) + 1, Qty = qty, Smv = smv, Etd = etd, Eff = eff };
            var dates = LinePlanner.Schedule(line, open.Append(trial), calendar, today);
            var mine = dates[trial.Id];
            var before = open.Select(r => dates[r.Id]).ToList();
            var until = before.Count > 0 ? before.Max(d => d.Output) : today;
            result.Add(new PlacementOption(line, mine.Input.AddDays(line.InputBefore), mine.Output, mine.Stock,
                etd is { } due ? due.DayNumber - mine.Stock.DayNumber : null, mine.Days, eff, known.Count > 0, same.Count,
                open.Count, before.Count(d => d.Late), Math.Max(0, until.DayNumber - today.DayNumber) / 7, same.Sum(r => r.Qty)));
        }
        var asked = !string.IsNullOrEmpty(category);
        return result.OrderByDescending(o => o.OnTime)
            .ThenByDescending(o => o.OnTime && etd != null && asked && o.Experience > 0)
            .ThenBy(o => o.Finish).ThenByDescending(o => o.Experience).ToList();
    }
}
