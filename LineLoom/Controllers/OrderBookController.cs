using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class OrderBookFilter
{
    public string Tab { get; set; } = "Open";          // Open | Shipped | Cancelled | All
    public string? From { get; set; }                   // yyyy-MM, first month of the range (inclusive)
    public string? To { get; set; }                     // yyyy-MM, last month of the range (inclusive)
    public string DateBy { get; set; } = "Req";         // Req = REQ DATE, Rec = RECEIVED DATE, Prod = After Adjust 28 days
    public int? Year { get; set; }                      // old links (Summary): whole year → From/To
    public string? Month { get; set; }                  // old links (Summary): one month → From/To
    public string? Segment { get; set; }
    public string? Category { get; set; }               // main category
    public string? Factory { get; set; }
    public string? Location { get; set; }
    public string? Q { get; set; }                      // PO / contract / model / colour / D365
    public bool Backlog { get; set; }
    public bool PartCancelled { get; set; }             // lines with a partial cancel
    public string? Focus { get; set; }                  // work queue: open | overdue | month | new | sewing | ready
}

public record OrderBookTotals(int Lines, int Qty, decimal Minutes, int Produced, int ToBeSewn, int Shipped, int Balance, decimal BalanceMin, decimal Fob, decimal Cm);

public class OrderBookVm
{
    public OrderBookRegion Region { get; set; }
    public OrderBookFilter F { get; set; } = new();
    public PagedResult<OrderBookEntry> Page { get; set; } = new();
    public OrderBookTotals Totals { get; set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    public Dictionary<string, int> TabCounts { get; set; } = new();
    /// <summary>Work queues (open lines only): key → (lines, pieces).</summary>
    public Dictionary<string, (int N, int Pcs)> Queues { get; set; } = new();
    public List<int> Years { get; set; } = new();
    /// <summary>Month buttons: the year shown and order lines per month (1..12) on the chosen date type.</summary>
    public int MonthYear { get; set; }
    public int[] MonthCounts { get; set; } = new int[13];
    public List<string> Segments { get; set; } = new();
    public List<string> Categories { get; set; } = new();
    public List<string> Factories { get; set; } = new();
    public List<string> Locations { get; set; } = new();
    public List<ObColumn> Columns { get; set; } = new();
    public bool CanEdit { get; set; }
}

public class OrderBookMonthRow { public string? Month { get; set; } public int Qty { get; set; } }

public class OrderBookForm
{
    public Guid? Id { get; set; }
    public string Segment { get; set; } = "Main";
    public DateOnly? ReceivedDate { get; set; }
    public DateOnly? RequiredDate { get; set; }
    public int StandardLeadDays { get; set; } = 120;
    public int AdjustDays { get; set; } = 28;
    public string? ContractNo { get; set; }
    public string MiePo { get; set; } = "";
    public string? D365Po { get; set; }
    public string Model { get; set; } = "";
    public string? Quality { get; set; }
    public string? Colour { get; set; }
    public int Qty { get; set; }
    public string? Location { get; set; }
    public decimal Smv { get; set; }
    public string? MainCategory { get; set; }
    public string? Category { get; set; }
    public int? CategoryNumber { get; set; }
    public string? Comments { get; set; }
    public int OpeningProduced { get; set; }
    public int ShippedQty { get; set; }
    public DateOnly? ShipDate { get; set; }
    public decimal? Fob { get; set; }
    public decimal? Cm { get; set; }
    public string? Mqc { get; set; }
    public bool Cancelled { get; set; }
    public DateOnly? CancelledOn { get; set; }
    public List<OrderBookMonthRow> Months { get; set; } = new();
}

public class OrderBookEditVm
{
    public OrderBookRegion Region { get; set; }
    public OrderBookForm Form { get; set; } = new();
    public OrderBookEntry? Entry { get; set; }
    public List<string> Categories { get; set; } = new();
    public List<string> MainCategories { get; set; } = new();
    public List<string> Locations { get; set; } = new();
    /// <summary>Master rows used to fill a line in when a model / category / main category is picked.</summary>
    public List<OrderBookMaster> Models { get; set; } = new();
    public List<OrderBookMaster> CategoryMaster { get; set; } = new();
    public List<OrderBookMaster> MainCategoryMaster { get; set; } = new();
    public List<string> Segments { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public bool CanEdit { get; set; }
}

public class ProductionRow { public Guid Id { get; set; } public int MonthQty { get; set; } public int Shipped { get; set; } public DateOnly? ShipDate { get; set; } }

public class OrderBookProductionVm
{
    public OrderBookRegion Region { get; set; }
    public DateOnly Month { get; set; }
    public OrderBookFilter F { get; set; } = new();
    public PagedResult<OrderBookEntry> Page { get; set; } = new();
    public List<int> Years { get; set; } = new();
    public List<string> Segments { get; set; } = new();
    public List<string> Factories { get; set; } = new();
    public List<string> Locations { get; set; } = new();
}

public record SummaryRow(string Key, int Lines, int Qty, decimal Minutes, int Produced, int ToBeSewn, int Shipped, int Balance, decimal Fob);
public record ProducedMonthRow(DateOnly Month, int Pcs, decimal Minutes);

public class OrderBookSummaryVm
{
    public OrderBookRegion Region { get; set; }
    public int Year { get; set; }
    public List<int> Years { get; set; } = new();
    public string? Segment { get; set; }
    public List<string> Segments { get; set; } = new();
    public List<SummaryRow> ByMonth { get; set; } = new();
    public List<SummaryRow> ByCategory { get; set; } = new();
    public List<SummaryRow> ByFactory { get; set; } = new();
    public List<ProducedMonthRow> Produced { get; set; } = new();
    public int Backlog { get; set; }
    public int Cancelled { get; set; }
    public int PartCancelledPcs { get; set; }
    /// <summary>The year's lines (not cancelled), for the insights section.</summary>
    public List<OrderBookEntry> Rows { get; set; } = new();
    /// <summary>Ordered pieces per required month (Jan..Dec) of the year before.</summary>
    public int[] PreviousYearQty { get; set; } = new int[12];
}

public class OrderBookImportVm
{
    public OrderBookRegion Region { get; set; }
    public string? Token { get; set; }
    public string? FileName { get; set; }
    public List<OrderBookSheetInfo> Sheets { get; set; } = new();
    public List<OrderBookSheetResult>? Results { get; set; }
    public string? Error { get; set; }
    /// <summary>Segment choices: the Segment master, or the built-in list when the master is empty.</summary>
    public List<string> Segments { get; set; } = OrderBookRules.Segments.ToList();
}

[Route("OrderBook")]
public class OrderBookController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    private readonly OrderBookImportService _import;
    public OrderBookController(LineLoomDbContext db, AuditService audit, OrderBookImportService import) { _db = db; _audit = audit; _import = import; }

    private bool CanEdit => Me.Has(Permissions.OrdersEdit);
    private static string Base(OrderBookRegion r) => "/OrderBook/" + OrderBookRules.Slug(r);

    private IQueryable<OrderBookEntry> Book(OrderBookRegion r) => _db.OrderBook.Where(e => e.Region == r);

    /// <summary>
    /// Default month range when the link names none: January to December of the current year, on every tab.
    /// Clearing From/To in the filter (empty values sent) shows every month.
    /// </summary>
    private void DefaultRange(OrderBookFilter f)
    {
        var qs = Request.Query;
        if (qs.ContainsKey("From") || qs.ContainsKey("To") || qs.ContainsKey("Year") || qs.ContainsKey("Month")) return;
        f.From = $"{Today.Year:0000}-01";
        f.To = $"{Today.Year:0000}-12";
    }

    private IQueryable<OrderBookEntry> Filtered(OrderBookRegion r, OrderBookFilter f, bool tab = true)
    {
        var q = Book(r);
        if (tab)
            q = f.Tab switch
            {
                "Shipped" => q.Where(e => !e.Cancelled && e.ShippedQty >= e.Qty),
                "Cancelled" => q.Where(e => e.Cancelled),
                "All" => q,
                _ => q.Where(e => !e.Cancelled && e.ShippedQty < e.Qty),
            };
        // month range ("between year-month and year-month") on the chosen date
        if (f.Year != null) { f.From = $"{f.Year:0000}-01"; f.To = $"{f.Year:0000}-12"; f.Year = null; }
        if (!string.IsNullOrWhiteSpace(f.Month)) { f.From = f.To = f.Month; f.Month = null; }
        // From / To are full dates (yyyy-MM-dd); quick ranges and old links give a whole month (yyyy-MM)
        var hasFrom = TryBound(f.From, false, out var from); var hasTo = TryBound(f.To, true, out var to);
        if (hasFrom && hasTo && from > to)
        {
            (f.From, f.To) = (f.To, f.From);
            TryBound(f.From, false, out from); TryBound(f.To, true, out to);
        }
        // whole months are kept as yyyy-MM so the quick-range chips still light up
        if (hasFrom && from.Day == 1) f.From = from.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (hasTo && to.AddDays(1).Day == 1) f.To = to.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (hasFrom || hasTo)
        {
            var end = hasTo ? to.AddDays(1) : DateOnly.MaxValue;
            if (!hasFrom) from = DateOnly.MinValue;
            q = f.DateBy switch
            {
                "Rec" => q.Where(e => e.ReceivedDate >= from && e.ReceivedDate < end),
                "Prod" => q.Where(e => e.RequiredDate != null && e.RequiredDate.Value.AddDays(-e.AdjustDays) >= from && e.RequiredDate.Value.AddDays(-e.AdjustDays) < end),
                _ => q.Where(e => e.RequiredDate >= from && e.RequiredDate < end),
            };
        }
        if (!string.IsNullOrWhiteSpace(f.Segment)) q = q.Where(e => e.Segment == f.Segment);
        if (!string.IsNullOrWhiteSpace(f.Category)) q = q.Where(e => e.MainCategory == f.Category);
        if (!string.IsNullOrWhiteSpace(f.Factory)) q = q.Where(e => e.Factory == f.Factory);
        if (!string.IsNullOrWhiteSpace(f.Location)) q = q.Where(e => e.Location == f.Location);
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var s = f.Q.Trim();
            q = q.Where(e => e.MiePo.Contains(s) || e.Model.Contains(s) || (e.ContractNo != null && e.ContractNo.Contains(s)) || (e.Colour != null && e.Colour.Contains(s))
                || (e.D365Po != null && e.D365Po.Contains(s)) || (e.Quality != null && e.Quality.Contains(s)) || (e.Category != null && e.Category.Contains(s)));
        }
        if (f.PartCancelled) q = q.Where(e => e.CancelledQty > 0);
        if (!string.IsNullOrEmpty(f.Focus))
        {
            var td = Today; var ms = new DateOnly(td.Year, td.Month, 1); var me = ms.AddMonths(1);
            q = q.Where(e => !e.Cancelled && e.ShippedQty < e.Qty);
            q = f.Focus switch
            {
                "overdue" => q.Where(e => e.ProducedQty < e.Qty && e.RequiredDate != null && e.RequiredDate.Value.AddDays(-e.AdjustDays) < td),
                "month" => q.Where(e => e.RequiredDate >= ms && e.RequiredDate < me),
                "sewing" => q.Where(e => e.ProducedQty > 0 && e.ProducedQty < e.Qty),
                "ready" => q.Where(e => e.ProducedQty >= e.Qty),
                "new" => q.Where(e => e.ProducedQty == 0),
                _ => q,
            };
        }
        if (f.Backlog)
        {
            var today = Today;
            q = q.Where(e => !e.Cancelled && e.ProducedQty < e.Qty && e.RequiredDate != null && e.RequiredDate.Value.AddDays(-e.AdjustDays) < today);
        }
        return q;
    }

    /// <summary>One end of the date filter: a full date, or a month meaning its first (or last) day.</summary>
    private static bool TryBound(string? s, bool last, out DateOnly d)
    {
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return true;
        if (!TryMonth(s, out d)) return false;
        if (last) d = d.AddMonths(1).AddDays(-1);
        return true;
    }

    private static bool TryMonth(string? s, out DateOnly m)
    {
        m = default;
        if (string.IsNullOrWhiteSpace(s) || !DateOnly.TryParseExact(s + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        m = d; return true;
    }

    private static async Task<OrderBookTotals> TotalsAsync(IQueryable<OrderBookEntry> q)
    {
        var t = await q.GroupBy(_ => 1).Select(g => new
        {
            N = g.Count(), Qty = g.Sum(e => e.Qty), Min = g.Sum(e => e.Qty * e.Smv), Prod = g.Sum(e => e.ProducedQty),
            Sew = g.Sum(e => e.Qty > e.ProducedQty ? e.Qty - e.ProducedQty : 0), Ship = g.Sum(e => e.ShippedQty),
            Bal = g.Sum(e => e.Qty > e.ShippedQty ? e.Qty - e.ShippedQty : 0), BalMin = g.Sum(e => (e.Qty > e.ShippedQty ? e.Qty - e.ShippedQty : 0) * e.Smv),
            Fob = g.Sum(e => (e.Fob ?? 0) * e.Qty), Cm = g.Sum(e => (e.Cm ?? 0) * e.Qty),
        }).FirstOrDefaultAsync();
        return t is null ? new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0) : new(t.N, t.Qty, t.Min, t.Prod, t.Sew, t.Ship, t.Bal, t.BalMin, t.Fob, t.Cm);
    }

    private async Task<List<string>> DistinctAsync(OrderBookRegion r, System.Linq.Expressions.Expression<Func<OrderBookEntry, string?>> sel)
        => (await Book(r).Select(sel).Where(s => s != null && s != "").Distinct().ToListAsync()).Select(s => s!).OrderBy(s => s).ToList();

    /// <summary>Segment choices for a region: the Segment master (active), or the built-in list while the master is empty.</summary>
    private async Task<List<string>> SegmentChoicesAsync(OrderBookRegion r)
    {
        var m = await _db.OrderBookMasters.Where(x => x.Kind == ObMasterKind.Segment && x.Active).OrderBy(x => x.Name).Select(x => x.Name).ToListAsync();
        return m.Count > 0 ? m : OrderBookRules.Segments.ToList();
    }

    /// <summary>Factory of a sewing location: the Location master's factory, else the first part of the name ("CON 3" → CON).</summary>
    private async Task<string?> FactoryForAsync(OrderBookRegion r, string? location)
    {
        if (string.IsNullOrWhiteSpace(location)) return null;
        var loc = location.Trim();
        var f = await _db.OrderBookMasters.Where(x => x.Kind == ObMasterKind.Location && x.Name == loc).Select(x => x.Factory).FirstOrDefaultAsync();
        return string.IsNullOrWhiteSpace(f) ? OrderBookRules.FactoryOf(loc) : f;
    }

    private async Task<List<int>> YearsAsync(OrderBookRegion r)
        => await Book(r).Where(e => e.RequiredDate != null).Select(e => e.RequiredDate!.Value.Year).Distinct().OrderByDescending(y => y).ToListAsync();

    // ---------------- list ----------------
    [HttpGet("{region}")]
    public async Task<IActionResult> Index(OrderBookRegion region, [FromQuery] OrderBookFilter f, int page = 1, int pageSize = PagingExtensions.All)
    {
        DefaultRange(f);
        var q = Filtered(region, f);
        var paged = await q.Include(e => e.Months).AsSplitQuery()
            .OrderBy(e => e.RequiredDate == null).ThenBy(e => e.RequiredDate).ThenBy(e => e.ContractNo).ThenBy(e => e.MiePo).ToPagedAsync(page, pageSize);
        var noTab = Filtered(region, f, tab: false);
        // work queues: counted with the person's other filters, but not the queue / tab they are looking at
        var queues = new Dictionary<string, (int, int)>();
        var keepFocus = f.Focus; var (keepFrom, keepTo) = (f.From, f.To);
        foreach (var key in new[] { "open", "overdue", "month", "new", "sewing", "ready" })
        {
            f.Focus = key;
            // overdue looks at every period (old backlog must not hide), due-this-month at this month only
            if (key == "overdue") { f.From = "2000-01"; f.To = "2100-12"; }
            else if (key == "month") { f.From = f.To = Today.ToString("yyyy-MM", CultureInfo.InvariantCulture); }
            else { f.From = keepFrom; f.To = keepTo; }
            var qq = Filtered(region, f, tab: false);
            var n = await qq.CountAsync();
            var pcs = key is "ready" or "month" or "open" ? await qq.SumAsync(e => e.Qty - e.ShippedQty) : await qq.SumAsync(e => e.Qty - e.ProducedQty);
            queues[key] = (n, pcs);
        }
        f.Focus = keepFocus; f.From = keepFrom; f.To = keepTo;
        // month buttons: the year the range sits in (else this year), counted with every other filter
        var monthYear = TryBound(f.From, false, out var fy) && TryBound(f.To, true, out var ty) && fy.Year == ty.Year ? fy.Year : Today.Year;
        f.From = $"{monthYear:0000}-01"; f.To = $"{monthYear:0000}-12";
        var mq = Filtered(region, f);
        var dates = f.DateBy switch
        {
            "Rec" => await mq.Select(e => e.ReceivedDate).ToListAsync(),
            "Prod" => await mq.Select(e => e.RequiredDate == null ? (DateOnly?)null : e.RequiredDate.Value.AddDays(-e.AdjustDays)).ToListAsync(),
            _ => await mq.Select(e => e.RequiredDate).ToListAsync(),
        };
        var monthCounts = new int[13];
        foreach (var d in dates) if (d is { } dd && dd.Year == monthYear) monthCounts[dd.Month]++;
        f.From = keepFrom; f.To = keepTo;
        return View(new OrderBookVm
        {
            MonthYear = monthYear, MonthCounts = monthCounts,
            Region = region, F = f, Page = paged, CanEdit = CanEdit,
            Columns = await ColumnsAsync(region, q),
            Totals = await TotalsAsync(q), Queues = queues,
            TabCounts = new()
            {
                ["Open"] = await noTab.CountAsync(e => !e.Cancelled && e.ShippedQty < e.Qty),
                ["Shipped"] = await noTab.CountAsync(e => !e.Cancelled && e.ShippedQty >= e.Qty),
                ["Cancelled"] = await noTab.CountAsync(e => e.Cancelled),
                ["All"] = await noTab.CountAsync(),
            },
            Years = await YearsAsync(region),
            Segments = await DistinctAsync(region, e => e.Segment),
            Categories = await DistinctAsync(region, e => e.MainCategory),
            Factories = await DistinctAsync(region, e => e.Factory),
            Locations = await DistinctAsync(region, e => e.Location),
        });
    }

    /// <summary>The sheet's columns for these rows: month columns = months with production; FOB/CM and (International) Ship date only when some row has them.</summary>
    private static async Task<List<ObColumn>> ColumnsAsync(OrderBookRegion region, IQueryable<OrderBookEntry> q)
    {
        var months = await q.SelectMany(e => e.Months).Where(m => m.Qty != 0).Select(m => m.Month).Distinct().OrderBy(m => m).ToListAsync();
        var money = await q.AnyAsync(e => e.Fob != null || e.Cm != null);
        var ship = region == OrderBookRegion.SL || await q.AnyAsync(e => e.ShipDate != null);
        return OrderBookColumns.For(region, months, money, ship);
    }

    // ---------------- export (same layout as the old workbook, formulas already worked out) ----------------
    [HttpGet("{region}/Export")]
    public async Task<IActionResult> Export(OrderBookRegion region, [FromQuery] OrderBookFilter f, [FromQuery] string[]? hide)
    {
        DefaultRange(f);
        var q = Filtered(region, f);
        var rows = await q.Include(e => e.Months).AsSplitQuery().OrderBy(e => e.RequiredDate).ThenBy(e => e.MiePo).Take(50000).AsNoTracking().ToListAsync();
        var cols = await ColumnsAsync(region, q);
        if (hide is { Length: > 0 })   // columns the user hid on screen are left out of the file too
        {
            var hidden = hide.ToHashSet(StringComparer.Ordinal);
            var kept = cols.Where(c => !hidden.Contains(c.Header)).ToList();
            if (kept.Count > 0) cols = kept;
        }
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet(OrderBookRules.Slug(region));
        for (var i = 0; i < cols.Count; i++)
        {
            var c = ws.Cell(1, i + 1); c.Value = cols[i].Header; c.Style.Font.Bold = true; c.Style.Alignment.WrapText = true;
            c.Style.Fill.BackgroundColor = XLColor.FromHtml(cols[i].Calc ? "#E2E8F0" : "#E8ECF8");
        }
        var r = 2;
        foreach (var e in rows)
        {
            for (var i = 0; i < cols.Count; i++)
            {
                var cell = ws.Cell(r, i + 1);
                switch (cols[i].Value(e))
                {
                    case null: break;
                    case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd-MMM-yy"; break;
                    case int n: cell.Value = n; break;
                    case decimal n: cell.Value = n; cell.Style.NumberFormat.Format = cols[i].Kind == ObKind.Dec ? "0.00" : "#,##0.00"; break;
                    case var v: cell.Value = v.ToString(); break;
                }
            }
            r++;
        }
        var headCount = cols.Count;
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(1, r - 1), headCount).SetAutoFilter();
        ws.Columns().Width = 12; ws.Row(1).Height = 42;
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{OrderBookRules.Slug(region)}-order-book-{DateTime.Today:yyyyMMdd}.xlsx");
    }

    // ---------------- add / edit ----------------
    private async Task<OrderBookEditVm> EditVmAsync(OrderBookRegion region, OrderBookForm form, OrderBookEntry? entry)
    {
        // pick lists = the shared master (active rows) plus anything this book's lines already use
        var master = await _db.OrderBookMasters.Where(m => m.Active).OrderBy(m => m.Name).ToListAsync();
        List<string> Merge(ObMasterKind k, List<string> used) => master.Where(m => m.Kind == k).Select(m => m.Name)
            .Concat(used).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        return new()
        {
            Region = region, Form = form, Entry = entry, CanEdit = CanEdit,
            Categories = Merge(ObMasterKind.Category, await DistinctAsync(region, e => e.Category)),
            MainCategories = Merge(ObMasterKind.MainCategory, await DistinctAsync(region, e => e.MainCategory)),
            Locations = Merge(ObMasterKind.Location, await DistinctAsync(region, e => e.Location)),
            Models = master.Where(m => m.Kind == ObMasterKind.Model).ToList(),
            CategoryMaster = master.Where(m => m.Kind == ObMasterKind.Category).ToList(),
            MainCategoryMaster = master.Where(m => m.Kind == ObMasterKind.MainCategory).ToList(),
            Segments = Merge(ObMasterKind.Segment, new()) is { Count: > 0 } sg ? sg : OrderBookRules.Segments.ToList(),
        };
    }

    [HttpGet("{region}/New")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> New(OrderBookRegion region)
        => View("Edit", await EditVmAsync(region, new OrderBookForm { StandardLeadDays = OrderBookRules.DefaultLeadDays(region), ReceivedDate = Today }, null));

    /// <summary>The master used to be per book; both books now share /OrderBook/Master.</summary>
    [HttpGet("{region}/Master")]
    public IActionResult OldMaster(OrderBookRegion region, string? kind) => Redirect(OrderBookMasterController.Path + (string.IsNullOrEmpty(kind) ? "" : "?kind=" + Uri.EscapeDataString(kind)));

    [HttpGet("{region}/Edit/{id:guid}")]
    public async Task<IActionResult> Edit(OrderBookRegion region, Guid id)
    {
        var e = await Book(region).Include(x => x.Months).FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        var form = new OrderBookForm
        {
            Id = e.Id, Segment = e.Segment, ReceivedDate = e.ReceivedDate, RequiredDate = e.RequiredDate, StandardLeadDays = e.StandardLeadDays, AdjustDays = e.AdjustDays,
            ContractNo = e.ContractNo, MiePo = e.MiePo, D365Po = e.D365Po, Model = e.Model, Quality = e.Quality, Colour = e.Colour, Qty = e.Qty, Location = e.Location,
            Smv = e.Smv, MainCategory = e.MainCategory, Category = e.Category, CategoryNumber = e.CategoryNumber, Comments = e.Comments, OpeningProduced = e.OpeningProduced, ShippedQty = e.ShippedQty,
            ShipDate = e.ShipDate, Fob = e.Fob, Cm = e.Cm, Mqc = e.Mqc, Cancelled = e.Cancelled, CancelledOn = e.CancelledOn,
            Months = e.Months.OrderBy(m => m.Month).Select(m => new OrderBookMonthRow { Month = m.Month.ToString("yyyy-MM"), Qty = m.Qty }).ToList(),
        };
        return View(await EditVmAsync(region, form, e));
    }

    [HttpPost("{region}/Save")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Save(OrderBookRegion region, OrderBookForm form, string? returnUrl)
    {
        var errors = new List<string>();
        form.MiePo = (form.MiePo ?? "").Trim(); form.Model = (form.Model ?? "").Trim();
        if (form.MiePo.Length == 0) errors.Add("MIE PO is required.");
        if (form.Model.Length == 0) errors.Add("Model is required.");
        if (form.Qty <= 0) errors.Add("Quantity must be more than zero.");
        if (form.Smv < 0) errors.Add("SMV cannot be negative.");
        if (form.ShippedQty < 0 || form.OpeningProduced < 0) errors.Add("Quantities cannot be negative.");
        if (form.ReceivedDate != null && form.RequiredDate != null && form.RequiredDate < form.ReceivedDate) errors.Add("Required date cannot be before the received date.");
        var months = new Dictionary<DateOnly, int>();
        foreach (var m in form.Months.Where(m => !string.IsNullOrWhiteSpace(m.Month) || m.Qty != 0))
        {
            if (!TryMonth(m.Month, out var d)) { errors.Add($"Production month '{m.Month}' is not a valid month."); continue; }
            if (m.Qty < 0) { errors.Add($"Produced pieces for {d:MMM yyyy} cannot be negative."); continue; }
            months[d] = months.GetValueOrDefault(d) + m.Qty;
        }
        if (form.MiePo.Length > 0 && await Book(region).AnyAsync(e => e.MiePo == form.MiePo && e.Id != form.Id))
            errors.Add($"MIE PO {form.MiePo} is already in the {OrderBookRules.Title(region)}.");

        OrderBookEntry? e = null;
        if (form.Id != null)
        {
            e = await Book(region).Include(x => x.Months).FirstOrDefaultAsync(x => x.Id == form.Id);
            if (e is null) return NotFound();
        }
        if (errors.Count > 0) { var vm = await EditVmAsync(region, form, e); vm.Errors = errors; return View("Edit", vm); }

        var isNew = e is null;
        var before = isNew ? null : Snapshot(e!);
        if (isNew) { e = new OrderBookEntry { Region = region }; _db.OrderBook.Add(e); }
        e!.Segment = string.IsNullOrWhiteSpace(form.Segment) ? "Main" : form.Segment.Trim();
        e.ReceivedDate = form.ReceivedDate; e.RequiredDate = form.RequiredDate; e.StandardLeadDays = form.StandardLeadDays; e.AdjustDays = form.AdjustDays;
        e.ContractNo = Clean(form.ContractNo); e.MiePo = form.MiePo; e.D365Po = Clean(form.D365Po); e.Model = form.Model; e.Quality = Clean(form.Quality); e.Colour = Clean(form.Colour);
        e.Qty = form.Qty; e.Location = Clean(form.Location); e.Factory = await FactoryForAsync(region, e.Location); e.Smv = form.Smv;
        e.MainCategory = Clean(form.MainCategory); e.Category = Clean(form.Category); e.CategoryNumber = form.CategoryNumber; e.Comments = Clean(form.Comments);
        e.OpeningProduced = form.OpeningProduced; e.ShippedQty = form.ShippedQty; e.ShipDate = form.ShipDate; e.Fob = form.Fob; e.Cm = form.Cm; e.Mqc = Clean(form.Mqc);
        e.Cancelled = form.Cancelled; e.CancelledOn = form.Cancelled ? form.CancelledOn ?? e.CancelledOn ?? Today : null;
        SetMonths(e, months);
        e.RecalcProduced();
        _audit.Record("OrderBook", e.Id.ToString(), $"{(isNew ? "Added" : "Updated")} {OrderBookRules.Slug(region)} order MIE PO {e.MiePo} ({e.Model})", isNew ? "Create" : "Update",
            before: before, after: Snapshot(e));
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = $"MIE PO {e.MiePo} saved.";
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Base(region));
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static object Snapshot(OrderBookEntry e) => new { e.MiePo, e.Model, e.Qty, e.Smv, e.RequiredDate, e.Location, e.ProducedQty, e.ShippedQty, e.ShipDate, e.Cancelled, e.CancelledQty };

    private void SetMonths(OrderBookEntry e, IReadOnlyDictionary<DateOnly, int> months)
    {
        foreach (var old in e.Months.Where(m => !months.ContainsKey(m.Month) || months[m.Month] == 0).ToList()) { e.Months.Remove(old); _db.OrderBookMonths.Remove(old); }
        foreach (var (m, q) in months.Where(x => x.Value != 0))
        {
            var cur = e.Months.FirstOrDefault(x => x.Month == m);
            if (cur is null) { cur = new OrderBookMonth { EntryId = e.Id, Entry = e, Month = m, Qty = q }; e.Months.Add(cur); _db.OrderBookMonths.Add(cur); }
            else cur.Qty = q;
        }
    }

    [HttpPost("{region}/Delete")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Delete(OrderBookRegion region, Guid[] ids, string? returnUrl)
    {
        var rows = await Book(region).Where(e => ids.Contains(e.Id)).ToListAsync();
        foreach (var e in rows) _audit.Record("OrderBook", e.Id.ToString(), $"Deleted {OrderBookRules.Slug(region)} order MIE PO {e.MiePo} ({e.Model})", "Delete", before: Snapshot(e));
        _db.OrderBook.RemoveRange(rows);
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = $"{rows.Count} order(s) deleted.";
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Base(region));
    }

    [HttpPost("{region}/Cancel")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Cancel(OrderBookRegion region, Guid[] ids, bool undo, string? returnUrl)
    {
        var rows = await Book(region).Where(e => ids.Contains(e.Id)).ToListAsync();
        foreach (var e in rows)
        {
            e.Cancelled = !undo; e.CancelledOn = undo ? null : Today;
            _audit.Record("OrderBook", e.Id.ToString(), $"{(undo ? "Restored" : "Cancelled")} {OrderBookRules.Slug(region)} order MIE PO {e.MiePo}", "Update");
        }
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = $"{rows.Count} order(s) {(undo ? "restored" : "marked as cancelled")}.";
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Base(region));
    }

    /// <summary>Partial cancel: take some pieces off the line. Qty drops by that many (so balances / minutes / values follow) and CancelledQty records it.</summary>
    [HttpPost("{region}/CancelPart")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> CancelPart(OrderBookRegion region, Guid id, int qty, DateOnly? cancelDate, string? reason, string? returnUrl)
    {
        var back = Url.IsLocalUrl(returnUrl) ? returnUrl! : $"{Base(region)}/Edit/{id}";
        var e = await Book(region).FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        var keep = Math.Max(1, e.ShippedQty);
        string? err = e.Cancelled ? "This order is already fully cancelled."
            : qty <= 0 ? "Enter how many pieces to cancel."
            : e.Qty - qty < 1 ? $"That is the whole order — use Mark as cancelled to cancel all {e.Qty:N0} pieces."
            : e.Qty - qty < e.ShippedQty ? $"{e.ShippedQty:N0} pieces are already shipped, so at most {e.Qty - keep:N0} can be cancelled."
            : null;
        if (err != null) { TempData["toast_err"] = err; return LocalRedirect(back); }
        var before = Snapshot(e);
        var date = cancelDate ?? Today;
        e.Qty -= qty; e.CancelledQty += qty;
        var note = $"Part cancelled {date:dd-MMM-yy}: {qty:N0} pcs" + (string.IsNullOrWhiteSpace(reason) ? "" : " – " + reason.Trim());
        e.Comments = Clean(string.IsNullOrWhiteSpace(e.Comments) ? note : e.Comments + " | " + note);
        if (e.Comments is { Length: > 500 } c) e.Comments = c[^500..];
        _audit.Record("OrderBook", e.Id.ToString(), $"Part cancelled {qty:N0} pcs of {OrderBookRules.Slug(region)} MIE PO {e.MiePo} (now {e.Qty:N0} of {e.OriginalQty:N0})", "Update", before: before, after: Snapshot(e));
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = $"{qty:N0} pcs cancelled from MIE PO {e.MiePo} — order is now {e.Qty:N0} pcs.";
        return LocalRedirect(back);
    }

    /// <summary>Puts the partly cancelled pieces back on the line (all of them, or the number given).</summary>
    [HttpPost("{region}/RestorePart")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> RestorePart(OrderBookRegion region, Guid id, int? qty, string? returnUrl)
    {
        var back = Url.IsLocalUrl(returnUrl) ? returnUrl! : $"{Base(region)}/Edit/{id}";
        var e = await Book(region).FirstOrDefaultAsync(x => x.Id == id);
        if (e is null) return NotFound();
        var n = Math.Min(qty is > 0 ? qty.Value : e.CancelledQty, e.CancelledQty);
        if (n <= 0) { TempData["toast_err"] = "Nothing to restore."; return LocalRedirect(back); }
        var before = Snapshot(e);
        e.Qty += n; e.CancelledQty -= n;
        _audit.Record("OrderBook", e.Id.ToString(), $"Restored {n:N0} part-cancelled pcs on {OrderBookRules.Slug(region)} MIE PO {e.MiePo} (now {e.Qty:N0})", "Update", before: before, after: Snapshot(e));
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = $"{n:N0} pcs restored on MIE PO {e.MiePo} — order is now {e.Qty:N0} pcs.";
        return LocalRedirect(back);
    }

    // ---------------- monthly production & shipping update (replaces typing into the month columns) ----------------
    [HttpGet("{region}/Production")]
    public async Task<IActionResult> Production(OrderBookRegion region, [FromQuery] OrderBookFilter f, string? pm, int page = 1, int pageSize = 50)
    {
        var m = TryMonth(pm, out var mm) ? mm : new DateOnly(Today.Year, Today.Month, 1);
        f.Tab = "Open";
        if (f.Tab != "Open" && string.IsNullOrEmpty(f.Focus)) DefaultRange(f);   // open work is never hidden here
        var q = Filtered(region, f).Where(e => e.ProducedQty < e.Qty || e.ShippedQty < e.Qty || e.Months.Any(x => x.Month == m));
        var paged = await q.Include(e => e.Months).OrderBy(e => e.Location).ThenBy(e => e.RequiredDate).ThenBy(e => e.MiePo).ToPagedAsync(page, pageSize);
        return View(new OrderBookProductionVm
        {
            Region = region, Month = m, F = f, Page = paged,
            Years = await YearsAsync(region),
            Segments = await DistinctAsync(region, e => e.Segment),
            Factories = await DistinctAsync(region, e => e.Factory),
            Locations = await DistinctAsync(region, e => e.Location),
        });
    }

    [HttpPost("{region}/Production")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> SaveProduction(OrderBookRegion region, string pm, List<ProductionRow> rows, string? returnUrl)
    {
        if (!TryMonth(pm, out var m)) { TempData["toast_err"] = "Pick a valid month."; return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Base(region)); }
        if (rows.Any(r => r.MonthQty < 0 || r.Shipped < 0)) { TempData["toast_err"] = "Quantities cannot be negative — nothing was saved."; return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Base(region)); }
        var ids = rows.Select(r => r.Id).ToList();
        var entries = await Book(region).Include(e => e.Months).Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id);
        var changed = 0;
        foreach (var r in rows)
        {
            if (!entries.TryGetValue(r.Id, out var e)) continue;
            var cur = e.Months.FirstOrDefault(x => x.Month == m);
            var curQty = cur?.Qty ?? 0;
            if (curQty == r.MonthQty && e.ShippedQty == r.Shipped && e.ShipDate == r.ShipDate) continue;
            var before = Snapshot(e);
            if (curQty != r.MonthQty)
            {
                var all = e.Months.ToDictionary(x => x.Month, x => x.Qty); all[m] = r.MonthQty;
                SetMonths(e, all);
                e.RecalcProduced();
            }
            e.ShippedQty = r.Shipped; e.ShipDate = r.ShipDate;
            _audit.Record("OrderBook", e.Id.ToString(), $"Production / shipping update {m:MMM yyyy} for MIE PO {e.MiePo}", "Update", before: before, after: Snapshot(e));
            changed++;
        }
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = changed == 0 ? "No changes to save." : $"{changed} order(s) updated for {m:MMMM yyyy}.";
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : Base(region) + "/Production?pm=" + m.ToString("yyyy-MM"));
    }

    // ---------------- summary (the pivot sheets) ----------------
    [HttpGet("{region}/Summary")]
    public async Task<IActionResult> Summary(OrderBookRegion region, int? year, string? segment)
    {
        var years = await YearsAsync(region);
        var y = year ?? (years.Contains(Today.Year) ? Today.Year : years.FirstOrDefault(Today.Year));
        var q = Book(region).Where(e => !e.Cancelled && e.RequiredDate != null && e.RequiredDate.Value.Year == y);
        if (!string.IsNullOrWhiteSpace(segment)) q = q.Where(e => e.Segment == segment);
        var rows = await q.AsNoTracking().ToListAsync();
        static SummaryRow Sum(string k, IEnumerable<OrderBookEntry> g)
        {
            var l = g.ToList();
            return new(k, l.Count, l.Sum(e => e.Qty), l.Sum(e => e.TotalMin), l.Sum(e => e.ProducedQty), l.Sum(e => e.ToBeSewn), l.Sum(e => e.ShippedQty), l.Sum(e => e.BalanceToShip), l.Sum(e => e.FobValue ?? 0));
        }
        var pm = Book(region).Where(e => !e.Cancelled).SelectMany(e => e.Months.Select(m => new { m.Month, m.Qty, e.Smv, e.Segment })).Where(x => x.Month.Year == y);
        if (!string.IsNullOrWhiteSpace(segment)) pm = pm.Where(x => x.Segment == segment);
        var produced = await pm.GroupBy(x => x.Month).Select(g => new { Month = g.Key, Pcs = g.Sum(x => x.Qty), Min = g.Sum(x => x.Qty * x.Smv) }).ToListAsync();
        var today = Today;
        var prevQ = Book(region).Where(e => !e.Cancelled && e.RequiredDate != null && e.RequiredDate.Value.Year == y - 1);
        if (!string.IsNullOrWhiteSpace(segment)) prevQ = prevQ.Where(e => e.Segment == segment);
        var prev = await prevQ.GroupBy(e => e.RequiredDate!.Value.Month).Select(g => new { Month = g.Key, Qty = g.Sum(e => e.Qty) }).ToListAsync();
        return View(new OrderBookSummaryVm
        {
            Rows = rows, PreviousYearQty = Enumerable.Range(1, 12).Select(mo => prev.FirstOrDefault(p => p.Month == mo)?.Qty ?? 0).ToArray(),
            Region = region, Year = y, Years = years.Count == 0 ? new() { y } : years, Segment = segment,
            Segments = await DistinctAsync(region, e => e.Segment),
            ByMonth = Enumerable.Range(1, 12).Select(mo => Sum(new DateTime(y, mo, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture), rows.Where(e => e.RequiredDate!.Value.Month == mo))).ToList(),
            ByCategory = rows.GroupBy(e => e.MainCategory ?? "(none)").Select(g => Sum(g.Key, g)).OrderByDescending(r => r.Minutes).ToList(),
            ByFactory = rows.GroupBy(e => e.Factory ?? "(no location)").Select(g => Sum(g.Key, g)).OrderByDescending(r => r.Minutes).ToList(),
            Produced = Enumerable.Range(1, 12).Select(mo => new DateOnly(y, mo, 1)).Select(d => produced.FirstOrDefault(p => p.Month == d) is { } p ? new ProducedMonthRow(d, p.Pcs, p.Min) : new ProducedMonthRow(d, 0, 0)).ToList(),
            Backlog = rows.Count(e => e.IsBacklog(today)),
            Cancelled = await Book(region).CountAsync(e => e.Cancelled && e.RequiredDate != null && e.RequiredDate.Value.Year == y),
            PartCancelledPcs = await Book(region).Where(e => !e.Cancelled && e.CancelledQty > 0 && e.RequiredDate != null && e.RequiredDate.Value.Year == y).SumAsync(e => e.CancelledQty),
        });
    }

    // ---------------- import from the old Excel workbook ----------------
    private static string ImportDir { get { var d = Path.Combine(Path.GetTempPath(), "lineloom-orderbook"); Directory.CreateDirectory(d); return d; } }
    private static string? ImportPath(string? token) => Guid.TryParse(token, out var g) ? Path.Combine(ImportDir, g.ToString("N") + ".xlsx") : null;

    // ---------------------------------------------------------------- buyer file (ETD production orders): match, review, approve
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BuyerFile> BuyerCache = new();

    private BuyerFile? LoadBuyer(string? token, string? fileName, OrderBookBuyerService svc)
    {
        if (token is null || ImportPath(token) is not { } path) return null;
        if (BuyerCache.TryGetValue(token, out var f)) return f;
        if (!System.IO.File.Exists(path)) return null;
        f = svc.Read(path, fileName ?? "buyer file.xlsx");
        if (BuyerCache.Count > 8) BuyerCache.Clear();
        BuyerCache[token] = f;
        return f;
    }

    [HttpGet("{region}/Buyer")]
    [RequirePermission(Permissions.OrdersEdit)]
    public IActionResult Buyer(OrderBookRegion region) => View("Buyer", new OrderBookBuyerVm { Region = region });

    [HttpPost("{region}/Buyer")]
    [RequirePermission(Permissions.OrdersEdit)]
    [RequestSizeLimit(100_000_000), RequestFormLimits(MultipartBodyLengthLimit = 100_000_000)]
    public async Task<IActionResult> BuyerUpload(OrderBookRegion region, IFormFile? file, [FromServices] OrderBookBuyerService svc)
    {
        var vm = new OrderBookBuyerVm { Region = region };
        if (file is null || file.Length == 0 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) { vm.Error = "Choose the buyer's .xlsx file."; return View("Buyer", vm); }
        var token = Guid.NewGuid().ToString("N");
        var path = ImportPath(token)!;
        await using (var fs = System.IO.File.Create(path)) await file.CopyToAsync(fs);
        try { var f = await Task.Run(() => svc.Read(path, Path.GetFileName(file.FileName))); BuyerCache[token] = f; }
        catch (Exception ex) { System.IO.File.Delete(path); vm.Error = ex.Message; return View("Buyer", vm); }
        return RedirectToAction(nameof(BuyerReview), new { region = OrderBookRules.Slug(region), token, fileName = Path.GetFileName(file.FileName) });
    }

    [HttpGet("{region}/Buyer/Review")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> BuyerReview(OrderBookRegion region, string token, string? fileName, string? show, string? q, int page = 1, [FromServices] OrderBookBuyerService? svc = null)
    {
        var vm = new OrderBookBuyerVm { Region = region, Token = token, Show = show ?? "new" };
        BuyerFile? f;
        try { f = await Task.Run(() => LoadBuyer(token, fileName, svc!)); } catch (Exception ex) { vm.Error = ex.Message; return View("Buyer", vm); }
        if (f is null) { vm.Error = "That upload has expired. Please upload the buyer's file again."; return View("Buyer", vm); }
        vm.File = f;
        var all = await svc!.MatchAsync(region, f);
        vm.Counts = all.GroupBy(r => r.State).ToDictionary(g => g.Key, g => (g.Count(), g.Sum(r => r.Order.Qty)));
        vm.WithWarnings = all.Count(r => r.Warnings.Count > 0 && r.State != BuyerState.Matched);
        var state = vm.Show switch { "changed" => BuyerState.Changed, "matched" => BuyerState.Matched, "cancelled" => BuyerState.Cancelled, _ => BuyerState.New };
        var rows = all.Where(r => r.State == state);
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim(); rows = rows.Where(r => r.Order.Po.Contains(t, StringComparison.OrdinalIgnoreCase) || r.Order.Model.Contains(t, StringComparison.OrdinalIgnoreCase) || r.Order.Colour.Contains(t, StringComparison.OrdinalIgnoreCase) || r.Order.Quality.Contains(t, StringComparison.OrdinalIgnoreCase)); }
        var list = rows.OrderBy(r => r.Order.Etd).ThenBy(r => r.Order.Po).ToList();
        const int size = 100;
        vm.Q = q; vm.Page = Math.Clamp(page, 1, Math.Max(1, (list.Count + size - 1) / size)); vm.PageSize = size; vm.Total = list.Count;
        vm.Rows = list.Skip((vm.Page - 1) * size).Take(size).ToList();
        vm.AllPos = list.Select(r => r.Order.Po).ToList();
        vm.NewPos = all.Where(r => r.State == BuyerState.New).Select(r => r.Order.Po).ToList();
        return View("BuyerReview", vm);
    }

    [HttpPost("{region}/Buyer/Approve")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 200000)]
    public async Task<IActionResult> BuyerApprove(OrderBookRegion region, string token, string? fileName, bool addNew, bool updateChanged, string[]? newEx, string[]? updEx, string[]? d365, [FromServices] OrderBookBuyerService svc)
    {
        var f = LoadBuyer(token, fileName, svc);
        if (f is null) { TempData["toast_err"] = "That upload has expired. Please upload the buyer's file again."; return RedirectToAction(nameof(Buyer), new { region = OrderBookRules.Slug(region) }); }
        var dmap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in d365 ?? Array.Empty<string>()) { var i = x.IndexOf('|'); if (i > 0 && x[(i + 1)..].Trim().Length > 0) dmap[x[..i]] = x[(i + 1)..].Trim(); }
        BuyerApproveResult r;
        try { r = await svc.ApproveAsync(region, f, addNew, new HashSet<string>(newEx ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase), updateChanged, new HashSet<string>(updEx ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase), dmap); }
        catch (InvalidOperationException ex) { TempData["toast_err"] = ex.Message; return RedirectToAction(nameof(BuyerReview), new { region = OrderBookRules.Slug(region), token, fileName }); }
        BuyerCache.TryRemove(token, out _);
        try { System.IO.File.Delete(ImportPath(token)!); } catch (IOException) { }
        TempData["toast_ok"] = $"Buyer file approved: {r.Added:N0} orders added to the {OrderBookRules.Title(region)}" + (r.Updated > 0 ? $", {r.Updated:N0} updated." : ".");
        return Redirect("/OrderBook/" + OrderBookRules.Slug(region) + "?Tab=Open&Focus=new");
    }

    [HttpGet("{region}/Import")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Import(OrderBookRegion region) => View(new OrderBookImportVm { Region = region, Segments = await SegmentChoicesAsync(region) });

    [HttpPost("{region}/Import")]
    [RequirePermission(Permissions.OrdersEdit)]
    [RequestSizeLimit(100_000_000), RequestFormLimits(MultipartBodyLengthLimit = 100_000_000)]
    public async Task<IActionResult> Upload(OrderBookRegion region, IFormFile? file)
    {
        var vm = new OrderBookImportVm { Region = region, Segments = await SegmentChoicesAsync(region) };
        if (file is null || file.Length == 0 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) { vm.Error = "Choose an .xlsx workbook."; return View("Import", vm); }
        foreach (var old in Directory.GetFiles(ImportDir, "*.xlsx").Where(p => System.IO.File.GetLastWriteTimeUtc(p) < DateTime.UtcNow.AddDays(-1)))
            try { System.IO.File.Delete(old); } catch (IOException) { }
        var token = Guid.NewGuid().ToString("N");
        var path = ImportPath(token)!;
        await using (var fs = System.IO.File.Create(path)) await file.CopyToAsync(fs);
        try { vm.Sheets = await Task.Run(() => _import.Scan(path)); }
        catch (Exception ex) { System.IO.File.Delete(path); vm.Error = "The workbook could not be read: " + ex.Message; return View("Import", vm); }
        vm.Token = token; vm.FileName = Path.GetFileName(file.FileName);
        return View("Import", vm);
    }

    [HttpPost("{region}/ImportRun")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> ImportRun(OrderBookRegion region, string token, string? fileName, List<string> sheet, List<string> segment, List<string> cancelled, List<string> selected)
    {
        var path = ImportPath(token);
        var vm = new OrderBookImportVm { Region = region, FileName = fileName, Segments = await SegmentChoicesAsync(region) };
        if (path is null || !System.IO.File.Exists(path)) { vm.Error = "The uploaded file has expired — upload it again."; return View("Import", vm); }
        var choices = new List<OrderBookSheetChoice>();
        for (var i = 0; i < sheet.Count; i++)
            if (selected.Contains(sheet[i]))
                choices.Add(new(sheet[i], vm.Segments.Contains(segment.ElementAtOrDefault(i) ?? "", StringComparer.OrdinalIgnoreCase) ? segment[i] : "Main", cancelled.Contains(sheet[i])));
        if (choices.Count == 0) { vm.Error = "Tick at least one sheet to import."; vm.Token = token; vm.Sheets = _import.Scan(path); return View("Import", vm); }
        // cancelled lists go last so they flag rows that the order sheets created
        choices = choices.OrderBy(c => c.Cancelled).ToList();
        try { vm.Results = await _import.ImportAsync(path, region, choices); }
        catch (Exception ex) { vm.Error = "Import stopped: " + (ex.InnerException?.Message ?? ex.Message); }
        finally { try { System.IO.File.Delete(path); } catch (IOException) { } }
        return View("Import", vm);
    }
}

public class OrderBookBuyerVm
{
    public OrderBookRegion Region { get; set; }
    public string? Token { get; set; }
    public string? Error { get; set; }
    public string Show { get; set; } = "new";
    public string? Q { get; set; }
    public BuyerFile? File { get; set; }
    public Dictionary<BuyerState, (int N, int Qty)> Counts { get; set; } = new();
    public int WithWarnings { get; set; }
    public List<BuyerRow> Rows { get; set; } = new();
    public List<string> AllPos { get; set; } = new();
    public List<string> NewPos { get; set; } = new();
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
    public int Total { get; set; }
    public int Count(BuyerState s) => Counts.TryGetValue(s, out var c) ? c.N : 0;
}
