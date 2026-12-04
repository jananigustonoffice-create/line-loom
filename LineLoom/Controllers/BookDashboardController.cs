using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public record BookSnapshot(OrderBookRegion Region, int Orders, int ToShip, decimal ToSewMin, int Overdue, decimal RunRateMin);

public record TrendRow(DateOnly Month, int Received, int Sewn);
public record ForecastChange(string Model, long Before, long Now);

public record ShipRow(DateOnly Shipped, DateOnly Required);

public class BookDashboardVm
{
    public OrderBookRegion Region { get; set; }
    public DateOnly Today { get; set; }
    public List<BookSnapshot> Books { get; set; } = new();
    /// <summary>Open lines of the selected book.</summary>
    public List<OrderBookEntry> Open { get; set; } = new();
    /// <summary>Forecast / booked / produced minutes: the next six months, starting with this month.</summary>
    public List<FcMonthRow> Ahead { get; set; } = new();
    public ForecastUpload? Forecast { get; set; }
    public List<FcCategoryRow> Categories { get; set; } = new();
    public int UnknownSmv { get; set; }
    /// <summary>Pieces received and sewn, last six months including this one.</summary>
    public List<TrendRow> Trend { get; set; } = new();
    /// <summary>Latest forecast against the one before it, only for the months both cover.</summary>
    public ForecastUpload? Previous { get; set; }
    public List<ForecastChange> Changes { get; set; } = new();
    /// <summary>Fully shipped orders of the last six months (and this one), for on-time delivery.</summary>
    public List<ShipRow> Shipped { get; set; } = new();
    /// <summary>Average minutes sewn per month by factory, last three full months.</summary>
    public Dictionary<string, decimal> FactoryRate { get; set; } = new();
}

/// <summary>Decision dashboard over the order book and the buyer forecast, one book (SL / International) at a time.</summary>
[Route("BookDashboard")]
public class BookDashboardController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly ForecastService _forecast;
    public BookDashboardController(LineLoomDbContext db, ForecastService forecast) { _db = db; _forecast = forecast; }

    [HttpGet("")]
    public Task<IActionResult> Index() => Show(OrderBookRegion.SL);

    [HttpGet("{region}")]
    public async Task<IActionResult> Show(OrderBookRegion region)
    {
        var today = Today;
        var month = new DateOnly(today.Year, today.Month, 1);
        var since = month.AddMonths(-3);
        var vm = new BookDashboardVm { Region = region, Today = today };

        foreach (var r in new[] { OrderBookRegion.SL, OrderBookRegion.International })
        {
            var open = await _db.OrderBook.AsNoTracking().Where(e => e.Region == r && !e.Cancelled && e.ShippedQty < e.Qty).ToListAsync();
            // run rate = average minutes sewn in the last three full months
            var sewn = await _db.OrderBookMonths.AsNoTracking().Where(m => m.Entry!.Region == r && !m.Entry.Cancelled && m.Month >= since && m.Month < month)
                .Select(m => new { m.Qty, m.Entry!.Smv }).ToListAsync();
            vm.Books.Add(new(r, open.Count, open.Sum(e => e.BalanceToShip), open.Sum(e => e.ToBeSewnMin), open.Count(e => e.IsBacklog(today)), sewn.Sum(x => x.Qty * x.Smv) / 3m));
            if (r == region) vm.Open = open;
        }

        var months = await _forecast.MonthsAsync(region, month.Year, null);
        if (month.Month > 7) months.AddRange(await _forecast.MonthsAsync(region, month.Year + 1, null));
        vm.Ahead = months.Where(m => m.Month >= month).OrderBy(m => m.Month).Take(6).ToList();

        vm.Forecast = await _db.ForecastUploads.AsNoTracking().Where(u => u.Region == region).OrderByDescending(u => u.SnapshotDate).FirstOrDefaultAsync();
        if (vm.Forecast != null)
        {
            var (rows, _, unknown) = await _forecast.CategoriesAsync(region, vm.Forecast);
            vm.Categories = rows;
            vm.UnknownSmv = unknown;
        }
        var first = month.AddMonths(-5);
        var next = month.AddMonths(1);
        var received = await _db.OrderBook.AsNoTracking().Where(e => e.Region == region && !e.Cancelled && e.ReceivedDate >= first && e.ReceivedDate < next)
            .Select(e => new { Date = e.ReceivedDate!.Value, e.Qty }).ToListAsync();
        var output = await _db.OrderBookMonths.AsNoTracking().Where(m => m.Entry!.Region == region && !m.Entry.Cancelled && m.Month >= first && m.Month < next)
            .Select(m => new { m.Month, m.Qty }).ToListAsync();
        vm.Trend = Enumerable.Range(0, 6).Select(i => first.AddMonths(i)).Select(d => new TrendRow(d,
            received.Where(x => x.Date.Year == d.Year && x.Date.Month == d.Month).Sum(x => x.Qty),
            output.Where(x => x.Month == d).Sum(x => x.Qty))).ToList();

        if (vm.Forecast is { } latest)
        {
            vm.Previous = await _db.ForecastUploads.AsNoTracking().Where(u => u.Region == region && u.SnapshotDate < latest.SnapshotDate).OrderByDescending(u => u.SnapshotDate).FirstOrDefaultAsync();
            if (vm.Previous is { } prev)
            {
                var from = latest.FirstMonth > prev.FirstMonth ? latest.FirstMonth : prev.FirstMonth;
                var to = latest.LastMonth < prev.LastMonth ? latest.LastMonth : prev.LastMonth;
                async Task<Dictionary<string, long>> ByModel(ForecastUpload u)
                {
                    var lines = await _db.ForecastLines.AsNoTracking().Where(l => l.UploadId == u.Id).ToListAsync();
                    return lines.GroupBy(l => l.Model, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(l =>
                    {
                        long sum = 0;
                        for (var d = from; d <= to; d = d.AddMonths(1)) sum += l.Months[(d.Year - u.FirstMonth.Year) * 12 + d.Month - u.FirstMonth.Month];
                        return sum;
                    }), StringComparer.OrdinalIgnoreCase);
                }
                if (from <= to)
                {
                    var now = await ByModel(latest);
                    var before = await ByModel(prev);
                    vm.Changes = now.Keys.Union(before.Keys, StringComparer.OrdinalIgnoreCase)
                        .Select(k => new ForecastChange(k, before.GetValueOrDefault(k), now.GetValueOrDefault(k)))
                        .Where(x => x.Now != x.Before).OrderByDescending(x => Math.Abs(x.Now - x.Before)).ToList();
                }
            }
        }
        var shipSince = month.AddMonths(-6);
        vm.Shipped = (await _db.OrderBook.AsNoTracking().Where(e => e.Region == region && !e.Cancelled && e.ShippedQty >= e.Qty && e.ShipDate >= shipSince && e.RequiredDate != null)
            .Select(e => new { Shipped = e.ShipDate!.Value, Required = e.RequiredDate!.Value }).ToListAsync()).Select(s => new ShipRow(s.Shipped, s.Required)).ToList();
        var byFactory = await _db.OrderBookMonths.AsNoTracking().Where(m => m.Entry!.Region == region && !m.Entry.Cancelled && m.Month >= since && m.Month < month)
            .Select(m => new { m.Entry!.Factory, m.Qty, m.Entry.Smv }).ToListAsync();
        vm.FactoryRate = byFactory.GroupBy(x => x.Factory ?? "(no location)").ToDictionary(g => g.Key, g => g.Sum(x => x.Qty * x.Smv) / 3m);
        return View("Show", vm);
    }
}
