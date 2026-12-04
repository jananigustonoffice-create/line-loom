using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

/// <summary>One analysis table. The first <see cref="Labels"/> columns are text; the rest are numbers (null shows as a dot).</summary>
public class AnalysisTable
{
    public List<string> Heads { get; set; } = new();
    public int Labels { get; set; } = 1;
    public List<object?[]> Rows { get; set; } = new();
    public object?[]? Total { get; set; }
    /// <summary>Banner over a run of columns: (first column, how many, text).</summary>
    public (int From, int Count, string Text)? Band { get; set; }
    /// <summary>Columns shaded as totals.</summary>
    public HashSet<int> Strong { get; set; } = new();
    /// <summary>Columns shaded where they have a value (month / band cells).</summary>
    public HashSet<int> Heat { get; set; } = new();
    public string? Note { get; set; }
}

/// <summary>Filters shared by every analysis tab. Months are yyyy-MM on REQ DATE.</summary>
public class AnalysisFilter
{
    public string? From { get; set; }
    public string? To { get; set; }
    public bool All { get; set; }                       // every required date, including orders without one
    public string? Segment { get; set; }
    public string? Factory { get; set; }
    public string? Location { get; set; }
    public string? Main { get; set; }
    public string? Category { get; set; }
    public string? Q { get; set; }                      // PO / model / colour

    /// <summary>The filters as query-string text ("&amp;From=…"), for links that must keep them.</summary>
    public string Query()
    {
        var parts = new (string Key, string? Value)[] { ("From", All ? null : From), ("To", All ? null : To), ("All", All ? "true" : null),
            ("Segment", Segment), ("Factory", Factory), ("Location", Location), ("Main", Main), ("Category", Category), ("Q", Q) };
        return string.Concat(parts.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"&{p.Key}={Uri.EscapeDataString(p.Value!)}"));
    }
}

public class OrderAnalysisVm
{
    public OrderBookRegion Region { get; set; }
    public string Tab { get; set; } = "status";
    public string Group { get; set; } = "hier";
    public AnalysisFilter F { get; set; } = new();
    public DateOnly Today { get; set; }
    public List<string> Segments { get; set; } = new();
    public List<string> Factories { get; set; } = new();
    public List<string> Locations { get; set; } = new();
    public List<string> Mains { get; set; } = new();
    public List<string> Categories { get; set; } = new();
    public AnalysisTable Table { get; set; } = new();
}

[Route("BookDashboard/{region}/Analysis")]
public class OrderAnalysisController : AppController
{
    private readonly LineLoomDbContext _db;
    public OrderAnalysisController(LineLoomDbContext db) => _db = db;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] SizeHeads = { "<300", "300-500", "500-1000", "1000-3000", ">3000" };
    private static int SizeBand(int q) => q < 300 ? 0 : q < 500 ? 1 : q < 1000 ? 2 : q <= 3000 ? 3 : 4;
    private static readonly string[] SmvHeads = { "SMV <15", "15-30", "30-45", "45-60", "60+" };
    private static int SmvBand(decimal s) => s < 15 ? 0 : s < 30 ? 1 : s < 45 ? 2 : s < 60 ? 3 : 4;

    private static string MainCat(OrderBookEntry e) => string.IsNullOrWhiteSpace(e.MainCategory) ? "(uncategorised)" : e.MainCategory!;
    private static string Cat(OrderBookEntry e) => string.IsNullOrWhiteSpace(e.Category) ? "(uncategorised)" : e.Category!;
    private static string MonthKey(OrderBookEntry e) => e.RequiredDate?.ToString("yyyy-MM", Inv) ?? "";
    private static string MonthName(OrderBookEntry e) => e.RequiredDate?.ToString("MMM yyyy", Inv) ?? "(no date)";
    private static decimal Round(decimal v) => Math.Round(v, 0);
    private static decimal? Avg(decimal minutes, long pcs) => pcs > 0 ? Math.Round(minutes / pcs, 2) : null;
    private static decimal? Pct(decimal a, decimal d) => d > 0 ? Math.Round(100 * a / d, 1) : null;
    private static object? Nz(decimal v) => v == 0 ? null : v;

    [HttpGet("")]
    public async Task<IActionResult> Show(OrderBookRegion region, [FromQuery] AnalysisFilter f, string tab = "status", string group = "hier", bool export = false)
    {
        var all = await _db.OrderBook.AsNoTracking().Where(e => e.Region == region).ToListAsync();

        static DateOnly? Month(string? v) => DateOnly.TryParseExact(v + "-01", "yyyy-MM-dd", Inv, DateTimeStyles.None, out var d) ? d : null;
        var from = Month(f.From);
        var to = Month(f.To);
        if (tab == "matrix") f.All = false;             // month columns need a range
        if (!f.All)
        {
            // opens on the current year; a single chosen end keeps the other end in the same year
            from ??= new DateOnly(to?.Year ?? Today.Year, 1, 1);
            to ??= new DateOnly(from.Value.Year, 12, 1);
            if (from > to) (from, to) = (to, from);
            if (tab == "matrix" && to > from.Value.AddMonths(23)) to = from.Value.AddMonths(23);
            f.From = from.Value.ToString("yyyy-MM", Inv);
            f.To = to.Value.ToString("yyyy-MM", Inv);
        }

        IEnumerable<OrderBookEntry> q = all;
        if (!f.All) { var end = to!.Value.AddMonths(1); q = q.Where(e => e.RequiredDate >= from && e.RequiredDate < end); }
        if (!string.IsNullOrWhiteSpace(f.Segment)) q = q.Where(e => e.Segment == f.Segment);
        if (!string.IsNullOrWhiteSpace(f.Factory)) q = q.Where(e => e.Factory == f.Factory);
        if (!string.IsNullOrWhiteSpace(f.Location)) q = q.Where(e => e.Location == f.Location);
        if (!string.IsNullOrWhiteSpace(f.Main)) q = q.Where(e => e.MainCategory == f.Main);
        if (!string.IsNullOrWhiteSpace(f.Category)) q = q.Where(e => e.Category == f.Category);
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var text = f.Q.Trim();
            bool Has(string? v) => v != null && v.Contains(text, StringComparison.OrdinalIgnoreCase);
            q = q.Where(e => Has(e.MiePo) || Has(e.Model) || Has(e.Colour) || Has(e.ContractNo));
        }
        var chosen = q.ToList();
        var live = chosen.Where(e => !e.Cancelled).ToList();

        // the whole set as one workbook, one sheet per report
        if (export && tab == "reports")
        {
            var mFrom = f.All ? new DateOnly(Today.Year, 1, 1) : from!.Value;
            var mTo = f.All ? new DateOnly(Today.Year, 12, 1) : to!.Value;
            if (mTo > mFrom.AddMonths(23)) mTo = mFrom.AddMonths(23);
            var inMonths = live.Where(e => e.RequiredDate >= mFrom && e.RequiredDate < mTo.AddMonths(1)).ToList();
            return Excel(region, f, $"{OrderBookRules.Slug(region)}-all-reports-{DateTime.Today:yyyyMMdd}.xlsx",
                ("Order status", Status(chosen)), ("Required-date loading", Loading(live)), ("Category workload", Category(live)),
                ("On-time delivery by category", OnTime(live)), ("Order-size concentration", Size(live, "hier")),
                ("Garment complexity", Complexity(live)), ("Model by month", Matrix(inMonths, mFrom, mTo)));
        }

        var table = tab switch
        {
            "loading" => Loading(live),
            "category" => Category(live),
            "ontime" => OnTime(live),
            "size" => Size(live, group),
            "complexity" => Complexity(live),
            "matrix" => Matrix(live, from!.Value, to!.Value),
            "reports" => new AnalysisTable(),
            _ => Status(chosen),
        };
        if (export)
        {
            var title = tab switch
            {
                "loading" => "Required-date loading", "category" => "Category workload", "ontime" => "On-time delivery by category",
                "size" => "Order-size concentration", "complexity" => "Garment complexity", "matrix" => "Model by month", _ => "Order status",
            };
            return Excel(region, f, $"{OrderBookRules.Slug(region)}-{tab}-{DateTime.Today:yyyyMMdd}.xlsx", (title, table));
        }

        List<string> Distinct(Func<OrderBookEntry, string?> pick) => all.Select(pick).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).Distinct().OrderBy(v => v).ToList();
        return View("Show", new OrderAnalysisVm
        {
            Region = region, Tab = tab, Group = group, F = f, Today = Today, Table = table,
            Segments = Distinct(e => e.Segment), Factories = Distinct(e => e.Factory), Locations = Distinct(e => e.Location),
            Mains = Distinct(e => e.MainCategory), Categories = Distinct(e => e.Category),
        });
    }

    private AnalysisTable Status(List<OrderBookEntry> rows)
    {
        var today = Today;
        string Of(OrderBookEntry e) => e.Cancelled ? "Cancelled" : e.ShippedQty >= e.Qty ? "Shipped" : e.ToBeSewn == 0 ? "Ready to ship" : e.ProducedQty > 0 ? "In production" : "Not started";
        var order = new[] { "Not started", "In production", "Ready to ship", "Shipped", "Cancelled" };
        var pcs = rows.Sum(e => (long)e.Qty);
        var t = new AnalysisTable { Heads = new() { "Order status", "Orders", "Total pcs", "% of pcs", "Minutes", "Overdue orders" }, Strong = { 2 } };
        foreach (var s in order)
        {
            var g = rows.Where(e => Of(e) == s).ToList();
            t.Rows.Add(new object?[] { s, g.Count, g.Sum(e => (long)e.Qty), Pct(g.Sum(e => (long)e.Qty), pcs), Round(g.Sum(e => e.TotalMin)), g.Count(e => e.IsBacklog(today)) });
        }
        t.Total = new object?[] { "Total", rows.Count, pcs, pcs > 0 ? 100m : null, Round(rows.Sum(e => e.TotalMin)), rows.Count(e => e.IsBacklog(today)) };
        t.Note = "Overdue = sewing not finished and production due date (REQ DATE less adjust days) passed.";
        return t;
    }

    private static AnalysisTable Loading(List<OrderBookEntry> rows)
    {
        var factories = rows.Select(e => e.Factory ?? "(no location)").Distinct().OrderBy(f => f).ToList();
        var t = new AnalysisTable { Heads = new() { "Required month", "Orders", "Total pcs", "Minutes", "To be sew (min)" }, Strong = { 3 } };
        t.Band = factories.Count > 0 ? (5, factories.Count, "Minutes by factory") : null;
        for (var i = 0; i < factories.Count; i++) { t.Heads.Add(factories[i]); t.Heat.Add(5 + i); }
        object?[] Row(string name, List<OrderBookEntry> g) => new object?[] { name, g.Count, g.Sum(e => (long)e.Qty), Round(g.Sum(e => e.TotalMin)), Round(g.Sum(e => e.ToBeSewnMin)) }
            .Concat(factories.Select(f => Nz(Round(g.Where(e => (e.Factory ?? "(no location)") == f).Sum(e => e.TotalMin))))).ToArray();
        foreach (var g in rows.GroupBy(MonthKey).OrderBy(g => g.Key)) { var l = g.ToList(); t.Rows.Add(Row(MonthName(l[0]), l)); }
        t.Total = Row("Total", rows);
        return t;
    }

    private static AnalysisTable Category(List<OrderBookEntry> rows)
    {
        var minutes = rows.Sum(e => e.TotalMin);
        var t = new AnalysisTable { Heads = new() { "Main category", "Category", "Orders", "Total pcs", "SMV", "Minutes", "% of minutes", "To be sew (min)" }, Labels = 2, Strong = { 5 } };
        object?[] Row(string a, string b, List<OrderBookEntry> g) => new object?[] { a, b, g.Count, g.Sum(e => (long)e.Qty), Avg(g.Sum(e => e.TotalMin), g.Sum(e => (long)e.Qty)), Round(g.Sum(e => e.TotalMin)), Pct(g.Sum(e => e.TotalMin), minutes), Round(g.Sum(e => e.ToBeSewnMin)) };
        foreach (var g in rows.GroupBy(e => (A: MainCat(e), B: Cat(e))).OrderByDescending(g => g.Sum(e => e.TotalMin))) t.Rows.Add(Row(g.Key.A, g.Key.B, g.ToList()));
        t.Total = Row("Total", "", rows);
        return t;
    }

    private static AnalysisTable OnTime(List<OrderBookEntry> rows)
    {
        var shipped = rows.Where(e => e.ShippedQty >= e.Qty && e.ShipDate != null && e.RequiredDate != null).ToList();
        var t = new AnalysisTable { Heads = new() { "Main category", "Category", "Shipped orders", "On time", "Late", "On-time %", "Average days late" }, Labels = 2, Strong = { 5 } };
        object?[] Row(string a, string b, List<OrderBookEntry> g)
        {
            var late = g.Where(e => e.ShipDate > e.RequiredDate).ToList();
            return new object?[] { a, b, g.Count, g.Count - late.Count, late.Count, Pct(g.Count - late.Count, g.Count),
                late.Count > 0 ? Math.Round((decimal)late.Average(e => e.ShipDate!.Value.DayNumber - e.RequiredDate!.Value.DayNumber), 1) : null };
        }
        foreach (var g in shipped.GroupBy(e => (A: MainCat(e), B: Cat(e))).OrderBy(g => g.Key.A).ThenBy(g => g.Key.B)) t.Rows.Add(Row(g.Key.A, g.Key.B, g.ToList()));
        t.Total = Row("Total", "", shipped);
        t.Note = $"On time = ship date on or before REQ DATE. Fully shipped orders only; {rows.Count(e => e.ShippedQty >= e.Qty && (e.ShipDate == null || e.RequiredDate == null)):N0} shipped orders without a ship or required date are left out.";
        return t;
    }

    private static AnalysisTable Size(List<OrderBookEntry> rows, string group)
    {
        // each key part: heading, sort value, shown value
        var month = ("Month", (Func<OrderBookEntry, string>)MonthKey, (Func<OrderBookEntry, string>)MonthName);
        var main = ("Main category", (Func<OrderBookEntry, string>)MainCat, (Func<OrderBookEntry, string>)MainCat);
        var cat = ("Category", (Func<OrderBookEntry, string>)Cat, (Func<OrderBookEntry, string>)Cat);
        var model = ("Model", (Func<OrderBookEntry, string>)(e => e.Model), (Func<OrderBookEntry, string>)(e => e.Model));
        var po = ("PO", (Func<OrderBookEntry, string>)(e => e.MiePo), (Func<OrderBookEntry, string>)(e => e.MiePo));
        Func<OrderBookEntry, string> where = e => string.IsNullOrWhiteSpace(e.Location) ? "(no location)" : e.Location!;
        var location = ("Location", where, where);
        var keys = group switch
        {
            "month" => new[] { month },
            "main" => new[] { main },
            "category" => new[] { cat },
            "model" => new[] { model },
            "po" => new[] { po },
            "location" => new[] { location },
            "chart" => new[] { main },
            _ => new[] { cat, main, model, po, location },
        };
        var n = keys.Length;
        var t = new AnalysisTable { Labels = n, Band = (n, SizeHeads.Length, "Order qty range (order count)") };
        t.Heads.AddRange(keys.Select(k => k.Item1));
        t.Heads.AddRange(SizeHeads);
        t.Heads.AddRange(new[] { "Total order count", "Total pcs", "SMV", "Minutes" });
        for (var i = 0; i < SizeHeads.Length; i++) t.Heat.Add(n + i);
        t.Strong.Add(n + 5); t.Strong.Add(n + 6);
        object?[] Row(IEnumerable<string> labels, List<OrderBookEntry> g)
        {
            var pcs = g.Sum(e => (long)e.Qty); var min = g.Sum(e => e.TotalMin);
            return labels.Cast<object?>()
                .Concat(Enumerable.Range(0, SizeHeads.Length).Select(i => Nz(g.Count(e => SizeBand(e.Qty) == i))))
                .Concat(new object?[] { g.Count, pcs, Avg(min, pcs), Round(min) }).ToArray();
        }
        string Key(OrderBookEntry e) => string.Join("\u0001", keys.Select(k => k.Item2(e)));
        foreach (var g in rows.GroupBy(Key).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)) { var l = g.ToList(); t.Rows.Add(Row(keys.Select(k => k.Item3(l[0])), l)); }
        t.Total = Row(Enumerable.Range(0, n).Select(i => i == 0 ? "Total" : ""), rows);
        t.Note = "Ranges: under 300 · 300–499 · 500–999 · 1,000–3,000 · over 3,000 pieces per order line. SMV is the average weighted by pieces.";
        return t;
    }

    private static AnalysisTable Complexity(List<OrderBookEntry> rows)
    {
        var t = new AnalysisTable { Heads = new() { "Main category" }, Band = (1, SmvHeads.Length, "Pieces by SMV band") };
        t.Heads.AddRange(SmvHeads);
        t.Heads.AddRange(new[] { "Total pcs", "Average SMV", "Minutes" });
        for (var i = 0; i < SmvHeads.Length; i++) t.Heat.Add(1 + i);
        t.Strong.Add(7);
        object?[] Row(string name, List<OrderBookEntry> g)
        {
            var pcs = g.Sum(e => (long)e.Qty); var min = g.Sum(e => e.TotalMin);
            return new object?[] { name }
                .Concat(Enumerable.Range(0, SmvHeads.Length).Select(i => Nz(g.Where(e => e.Smv > 0 && SmvBand(e.Smv) == i).Sum(e => (long)e.Qty))))
                .Concat(new object?[] { pcs, Avg(g.Where(e => e.Smv > 0).Sum(e => e.TotalMin), g.Where(e => e.Smv > 0).Sum(e => (long)e.Qty)), Round(min) }).ToArray();
        }
        foreach (var g in rows.GroupBy(MainCat).OrderByDescending(g => g.Sum(e => e.TotalMin))) t.Rows.Add(Row(g.Key, g.ToList()));
        t.Total = Row("Total", rows);
        t.Note = $"Higher SMV means a more complex garment. {rows.Count(e => e.Smv <= 0):N0} order lines without SMV are in Total pcs but in no band.";
        return t;
    }

    private static AnalysisTable Matrix(List<OrderBookEntry> rows, DateOnly from, DateOnly to)
    {
        var t = new AnalysisTable { Heads = new() { "Model", "Quality", "Colour", "Factory", "Line", "Main category", "Category" }, Labels = 7 };
        var months = new List<DateOnly>();
        for (var m = from; m <= to; m = m.AddMonths(1)) months.Add(m);
        foreach (var m in months) { t.Heat.Add(t.Heads.Count); t.Heads.Add(m.ToString("MMM yy", Inv)); }
        t.Strong.Add(t.Heads.Count); t.Heads.Add("Qty");
        // "CON 3" on factory CON is line 3
        string Line(OrderBookEntry e) => e.Location is not { } l ? "" : e.Factory is { Length: > 0 } f && l.StartsWith(f, StringComparison.OrdinalIgnoreCase) ? l[f.Length..].Trim() : l;
        object?[] Months(List<OrderBookEntry> g) => months.Select(m => Nz(g.Where(e => e.RequiredDate!.Value.Year == m.Year && e.RequiredDate!.Value.Month == m.Month).Sum(e => e.Qty)))
            .Append(g.Sum(e => (long)e.Qty)).ToArray();
        var groups = rows.GroupBy(e => (e.Model, Q: e.Quality ?? "", C: e.Colour ?? "", F: e.Factory ?? "", L: Line(e), Mc: MainCat(e), Ca: Cat(e)))
            .OrderBy(g => g.Key.Model).ThenBy(g => g.Key.Q).ThenBy(g => g.Key.C).ThenBy(g => g.Key.F).ThenBy(g => g.Key.L);
        foreach (var g in groups) t.Rows.Add(new object?[] { g.Key.Model, g.Key.Q, g.Key.C, g.Key.F, g.Key.L, g.Key.Mc, g.Key.Ca }.Concat(Months(g.ToList())).ToArray());
        t.Total = new object?[] { "Total", "", "", "", "", "", "" }.Concat(Months(rows)).ToArray();
        t.Note = "Order pieces by REQ DATE month, cancelled orders excluded.";
        return t;
    }

    private FileContentResult Excel(OrderBookRegion region, AnalysisFilter f, string file, params (string Title, AnalysisTable Table)[] sheets)
    {
        var chosen = new[] { ("Segment", f.Segment), ("Factory", f.Factory), ("Location", f.Location), ("Main category", f.Main), ("Category", f.Category), ("Search", f.Q) }
            .Where(x => !string.IsNullOrWhiteSpace(x.Item2)).Select(x => $"{x.Item1}: {x.Item2}");
        var period = f.All ? "All required dates" : $"REQ DATE {f.From} to {f.To}";
        var subtitle = string.Join("   |   ", new[] { OrderBookRules.Title(region), period }.Concat(chosen).Append($"Printed {DateTime.Now:dd-MMM-yyyy HH:mm}"));

        using var wb = new XLWorkbook();
        wb.Style.Font.FontName = "Calibri";
        wb.Style.Font.FontSize = 10;
        foreach (var (title, table) in sheets) AddSheet(wb, title, subtitle, table);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file);
    }

    private static void AddSheet(XLWorkbook wb, string title, string subtitle, AnalysisTable t)
    {
        var navy = XLColor.FromHtml("#312E81");
        var head = XLColor.FromHtml("#EDE9FE");
        var green = XLColor.FromHtml("#CFE3C0");
        var line = XLColor.FromHtml("#D9DCEC");
        var ws = wb.AddWorksheet(title.Length > 31 ? title[..31] : title);
        ws.ShowGridLines = false;
        var cols = t.Heads.Count;

        // title and filter lines
        ws.Cell(1, 1).Value = title;
        ws.Range(1, 1, 1, cols).Merge().Style.Fill.SetBackgroundColor(navy).Font.SetFontColor(XLColor.White).Font.SetBold().Font.SetFontSize(16)
            .Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetIndent(1);
        ws.Row(1).Height = 30;
        ws.Cell(2, 1).Value = subtitle;
        ws.Range(2, 1, 2, cols).Merge().Style.Fill.SetBackgroundColor(XLColor.FromHtml("#F5F3FF")).Font.SetFontColor(XLColor.FromHtml("#4C1D95")).Alignment.SetIndent(1);

        // headings; a banner (such as the quantity ranges) takes a row of its own
        var top = 4;
        var headRow = t.Band != null ? top + 1 : top;
        for (var i = 0; i < cols; i++)
        {
            var inBand = t.Band is { } b0 && i >= b0.From && i < b0.From + b0.Count;
            ws.Cell(inBand ? headRow : top, i + 1).Value = t.Heads[i];
            if (t.Band != null && !inBand) ws.Range(top, i + 1, headRow, i + 1).Merge();
        }
        ws.Range(top, 1, headRow, cols).Style.Fill.SetBackgroundColor(head).Font.SetFontColor(navy).Font.SetBold()
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText()
            .Border.SetInsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorderColor(XLColor.White);
        if (t.Band is { } band)
        {
            ws.Cell(top, band.From + 1).Value = band.Text;
            ws.Range(top, band.From + 1, top, band.From + band.Count).Merge().Style.Fill.SetBackgroundColor(XLColor.FromHtml("#FFF200")).Font.SetFontColor(XLColor.Black);
        }
        ws.Row(headRow).Height = 28;

        void Write(int row, object?[] cells)
        {
            for (var i = 0; i < cells.Length; i++)
            {
                var cell = ws.Cell(row, i + 1);
                switch (cells[i])
                {
                    case null: break;
                    case int n: cell.Value = n; cell.Style.NumberFormat.Format = "#,##0"; break;
                    case long n: cell.Value = n; cell.Style.NumberFormat.Format = "#,##0"; break;
                    case decimal n: cell.Value = n; cell.Style.NumberFormat.Format = n == Math.Floor(n) ? "#,##0" : "#,##0.00"; break;
                    case var v: cell.Value = v.ToString(); break;
                }
            }
        }

        var first = headRow + 1;
        var r = first;
        foreach (var row in t.Rows) Write(r++, row);
        var last = r - 1;

        if (last >= first)
        {
            var body = ws.Range(first, 1, last, cols);
            body.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(line)
                .Border.SetInsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorderColor(line);
            for (var row = first + 1; row <= last; row += 2) ws.Range(row, 1, row, cols).Style.Fill.SetBackgroundColor(XLColor.FromHtml("#F8F9FD"));
            ws.Range(first, 1, last, 1).Style.Font.SetBold();
            foreach (var i in t.Strong) ws.Range(first, i + 1, last, i + 1).Style.Fill.SetBackgroundColor(XLColor.FromHtml("#E3F0D9")).Font.SetBold();
            foreach (var i in t.Heat)
                for (var k = 0; k < t.Rows.Count; k++)
                    if (t.Rows[k][i] != null) ws.Cell(first + k, i + 1).Style.Fill.SetBackgroundColor(XLColor.FromHtml("#DCE6FD"));
            ws.Range(headRow, 1, last, cols).SetAutoFilter();
        }
        else
        {
            ws.Cell(first, 1).Value = "No orders for these filters.";
        }

        if (t.Total != null && t.Rows.Count > 0)
        {
            Write(r, t.Total);
            ws.Range(r, 1, r, cols).Style.Fill.SetBackgroundColor(green).Font.SetBold().Font.SetFontSize(11)
                .Border.SetTopBorder(XLBorderStyleValues.Medium).Border.SetTopBorderColor(XLColor.FromHtml("#6E9A55"));
            r++;
        }
        if (t.Note != null) { ws.Cell(r + 1, 1).Value = t.Note; ws.Cell(r + 1, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray); }

        for (var i = 0; i < cols; i++)
        {
            var longest = t.Rows.Select(x => x[i] is string v ? v.Length : 8).Append(Math.Min(t.Heads[i].Length, 14)).DefaultIfEmpty(10).Max();
            ws.Column(i + 1).Width = Math.Clamp(longest + 4, 11, 32);
        }
        ws.SheetView.FreezeRows(headRow);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.SetRowsToRepeatAtTop(top, headRow);
    }
}
