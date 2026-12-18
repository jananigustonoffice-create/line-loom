using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public record PlanBar(PlanRow Row, PlanDates Dates, DateOnly Start);
public record PlanBoardLine(PlanLine Line, List<PlanBar> Bars);

public class PlanBoardVm
{
    public OrderBookRegion Region { get; set; }
    public List<string> Factories { get; set; } = new();
    public string? Factory { get; set; }
    public bool Weekly { get; set; }
    public DateOnly From { get; set; }
    public int Days { get; set; }
    public List<PlanBoardLine> Lines { get; set; } = new();
    public Dictionary<DateOnly, PlanHoliday> Calendar { get; set; } = new();
}

/// <summary>The line plan drawn on a time line. Read only: the dates are the line plan's own, worked out the same way.</summary>
[Route("PlanBoard")]
public class PlanBoardController : AppController
{
    private readonly LineLoomDbContext _db;
    public PlanBoardController(LineLoomDbContext db) => _db = db;

    [HttpGet("{region}")]
    public async Task<IActionResult> Index(OrderBookRegion region, string? factory, string? view, DateOnly? from)
        => View("Index", await BuildAsync(region, factory, view, from));

    /// <summary>The board on the screen as Excel: the same factory, dates and Day / Week view, and the list of its open orders.</summary>
    [HttpGet("{region}/Excel")]
    public async Task<IActionResult> Excel(OrderBookRegion region, string? factory, string? view, DateOnly? from)
    {
        var vm = await BuildAsync(region, factory, view, from);
        using var wb = Workbook(vm, Today);
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        var name = new string($"{(region == OrderBookRegion.SL ? "SL" : "MM")}-{vm.Factory}".Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Line-level-board-{name}-{Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.xlsx");
    }

    private async Task<PlanBoardVm> BuildAsync(OrderBookRegion region, string? factory, string? view, DateOnly? from)
    {
        var all = await _db.PlanLines.AsNoTracking().Where(l => l.Region == region).Include(l => l.Rows).AsSplitQuery().ToListAsync();
        var calendar = await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == region).ToListAsync();
        var vm = new PlanBoardVm
        {
            Region = region,
            Factories = all.Select(l => l.Factory).Distinct().OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(),
            Weekly = view == "week",
            Calendar = calendar.ToDictionary(h => h.Date),
        };
        vm.Factory = vm.Factories.Contains(factory ?? "") ? factory : vm.Factories.FirstOrDefault();
        // the board starts on a Monday, a week back unless another date is asked for
        var first = from is { Year: >= 2000 and <= 2100 } f ? f : Today.AddDays(-7);
        vm.From = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        vm.Days = vm.Weekly ? 26 * 7 : 8 * 7;

        // sheet names sort by their line number ("L2-BL" before "L10")
        static int LineNo(string name) => int.TryParse(System.Text.RegularExpressions.Regex.Match(name, @"\d+").Value, out var n) ? n : int.MaxValue;
        foreach (var line in all.Where(l => l.Factory == vm.Factory).OrderBy(l => LineNo(l.Name)).ThenBy(l => l.Name))
        {
            var open = line.Rows.Where(r => !r.Completed).OrderBy(r => r.Seq).ToList();
            var dates = LinePlanner.Schedule(line, open, calendar, Today);
            // sewing starts when the order before ends; Input is that day less the line's input days
            vm.Lines.Add(new PlanBoardLine(line, open.Select(r => new PlanBar(r, dates[r.Id], dates[r.Id].Input.AddDays(line.InputBefore))).ToList()));
        }
        return vm;
    }

    public static XLWorkbook Workbook(PlanBoardVm vm, DateOnly today)
    {
        var inv = CultureInfo.InvariantCulture;
        var wb = new XLWorkbook();

        // sheet 1: the board. One narrow column a day (narrower for Week view) and one merged block for each order.
        var ws = wb.AddWorksheet("Board");
        var columns = vm.Days;
        XLColor Hex(string h) => XLColor.FromHtml(h);
        ws.Style.Font.FontSize = 9;
        ws.ShowGridLines = false;

        ws.Cell(1, 1).Value = $"{(vm.Region == OrderBookRegion.SL ? "SL" : "MM")} line level board - {vm.Factory} - {vm.From.ToString("dd MMM yyyy", inv)} to {vm.From.AddDays(columns - 1).ToString("dd MMM yyyy", inv)}";
        ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 14;

        // row 2: months. row 3: days, or weeks in Week view
        void Head(int rowNo, int fromCol, int toCol, string text)
        {
            var range = ws.Range(rowNo, fromCol, rowNo, toCol);
            if (toCol > fromCol) range.Merge();
            range.FirstCell().Value = text;
            range.Style.Fill.BackgroundColor = Hex("#1E293B"); range.Style.Font.FontColor = XLColor.White; range.Style.Font.Bold = true;
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            range.Style.Alignment.WrapText = true;
            range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; range.Style.Border.OutsideBorderColor = Hex("#475569");
        }
        for (var c = 0; c < columns;)
        {
            var month = vm.From.AddDays(c);
            var next = c;
            while (next < columns && vm.From.AddDays(next).Month == month.Month) next++;
            Head(2, c + 2, next + 1, month.ToString(next - c >= 4 ? "MMM yyyy" : "MMM", inv));
            c = next;
        }
        var size = vm.Weekly ? 7 : 1;
        for (var c = 0; c < columns; c += size)
        {
            var day = vm.From.AddDays(c);
            Head(3, c + 2, c + size + 1, vm.Weekly ? $"w{LinePlanner.Week(day.AddDays(1))}\n{day.Day}" : $"{day.Day}\n{day.ToString("ddd", inv)[..2]}");
        }
        Head(2, 1, 1, "Line"); Head(3, 1, 1, "");
        ws.Range(2, 1, 3, 1).Merge();

        var row = 4;
        var hidden = 0;
        foreach (var line in vm.Lines)
        {
            ws.Cell(row, 1).Value = line.Line.Name;
            // days off first; the orders are drawn over them
            for (var c = 0; c < columns; c++)
            {
                var day = vm.From.AddDays(c);
                vm.Calendar.TryGetValue(day, out var mark);
                var sunday = day.DayOfWeek == DayOfWeek.Sunday;
                if (sunday && mark?.Closed != false) ws.Cell(row, c + 2).Style.Fill.BackgroundColor = Hex("#E2E8F0");
                else if (!sunday && mark?.Closed == true) ws.Cell(row, c + 2).Style.Fill.BackgroundColor = Hex("#FECACA");
            }
            var free = 0;       // the first column no order has taken yet
            var shade = 0;
            foreach (var bar in line.Bars)
            {
                var start = Math.Max(free, bar.Start.DayNumber - vm.From.DayNumber);
                var end = bar.Dates.Output.DayNumber - vm.From.DayNumber - 1;   // the next order starts on the Output day
                if (bar.Dates.Output < vm.From || start >= columns) continue;
                if (bar.Start == bar.Dates.Output) end = start;
                if (end < start) { if (end >= 0) hidden++; continue; }
                end = Math.Min(end, columns - 1);
                var block = ws.Range(row, start + 2, row, end + 2);
                if (end > start) block.Merge();
                var late = bar.Dates.Late && bar.Row.Etd is { } etd ? bar.Dates.Stock.DayNumber - etd.DayNumber : 0;
                // only what fits is written: a short order shows its model, a very short one only its colour (all are on the Orders sheet)
                var room = (end - start + 1) * (vm.Weekly ? 1.8 : 4.6);
                var full = room >= 9;
                if (room >= 4) block.FirstCell().Value = full ? $"{bar.Row.Model}{(late > 0 ? $"  +{late}d" : "")}\n{bar.Row.MiePo}" : bar.Row.Model;
                // neighbours get different shades so each order is seen on its own
                block.Style.Fill.BackgroundColor = Hex(late > 0 ? "#FCA5A5" : PlanTags.Colour(bar.Row.Tag) ?? (shade++ % 2 == 0 ? "#99F6E4" : "#BFDBFE"));
                block.Style.Font.FontColor = Hex(late > 0 ? "#7F1D1D" : "#000000"); block.Style.Font.Bold = true;
                block.Style.Alignment.WrapText = full; block.Style.Alignment.ShrinkToFit = !full; block.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                block.Style.Border.OutsideBorder = XLBorderStyleValues.Medium; block.Style.Border.OutsideBorderColor = XLColor.White;
                free = end + 1;
            }
            ws.Row(row).Height = 30;
            ws.Range(row, 1, row, columns + 1).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            ws.Range(row, 1, row, columns + 1).Style.Border.BottomBorderColor = Hex("#94A3B8");
            row++;
        }
        ws.Row(2).Height = 16; ws.Row(3).Height = 28;
        ws.Column(1).Width = 18;
        ws.Range(4, 1, Math.Max(4, row - 1), 1).Style.Font.Bold = true;
        ws.Range(4, 1, Math.Max(4, row - 1), 1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Columns(2, columns + 1).Width = vm.Weekly ? 1.8 : 4.6;
        ws.SheetView.Freeze(3, 1);

        // the colour key, and what is not drawn
        var key = row + 1;
        foreach (var (colour, label) in new[] { ("#FCA5A5", "Late to " + PlanColumns.LateName(vm.Region) + " (+ days)"), ("#99F6E4", "On time (two shades, order by order)"), ("#E2E8F0", "Sunday"), ("#FECACA", "Factory closed") }
                     .Concat(PlanTags.All.Select(t => (t.Colour, t.Label))))
        {
            ws.Cell(key, 1).Style.Fill.BackgroundColor = Hex(colour);
            ws.Cell(key, 2).Value = label;
            key++;
        }
        if (hidden > 0) ws.Cell(key, 2).Value = $"{hidden} order(s) shorter than a day are not drawn: see the Orders sheet.";

        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.PaperSize = XLPaperSize.A3Paper;
        ws.PageSetup.FitToPages(vm.Weekly ? 3 : 1, 0);       // Week view is too wide to read on one page
        ws.PageSetup.SetRowsToRepeatAtTop(1, 3); ws.PageSetup.SetColumnsToRepeatAtLeft(1, 1);

        // sheet 2: every open order of the factory, also those outside the dates drawn
        var list = wb.AddWorksheet("Orders");
        var heads = new[] { "Line", "Model", "MIE PO", "D365 PO", "Description", "Color", "Qnty", "To sew", "Input", "Sewing starts", "Output", "Stock", PlanColumns.EtdName(vm.Region), "Days late (to " + PlanColumns.LateName(vm.Region) + ")", "Material" };
        for (var i = 0; i < heads.Length; i++) list.Cell(1, i + 1).Value = heads[i];
        var n = 2;
        foreach (var line in vm.Lines)
            foreach (var b in line.Bars)
            {
                var r = b.Row;
                var late = b.Dates.Late && r.Etd is { } etd ? b.Dates.Stock.DayNumber - etd.DayNumber : 0;
                XLCellValue[] values =
                {
                    line.Line.Name, r.Model, r.MiePo ?? "", r.D365Po ?? "", r.Description ?? "", r.Color ?? "", r.Qty, r.ToSew,
                    b.Dates.Input.ToDateTime(TimeOnly.MinValue), b.Start.ToDateTime(TimeOnly.MinValue), b.Dates.Output.ToDateTime(TimeOnly.MinValue), b.Dates.Stock.ToDateTime(TimeOnly.MinValue),
                    PlanColumns.ShownEtd(line.Line, r, b.Dates) is { } e ? e.ToDateTime(TimeOnly.MinValue) : Blank.Value, late > 0 ? late : Blank.Value,
                    b.Dates.Input <= today.AddDays(14) && r.MaterialPending ? "Not ready" : "",
                };
                for (var i = 0; i < values.Length; i++) list.Cell(n, i + 1).Value = values[i];
                if (late > 0) list.Cell(n, 14).Style.Fill.BackgroundColor = XLColor.FromHtml("#FECACA");
                n++;
            }
        var top = list.Range(1, 1, 1, heads.Length);
        top.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E293B"); top.Style.Font.FontColor = XLColor.White; top.Style.Font.Bold = true;
        list.SheetView.FreezeRows(1);
        list.Columns(9, 13).Style.DateFormat.Format = "dd-mmm-yy";
        list.Range(1, 1, Math.Max(1, n - 1), heads.Length).SetAutoFilter();
        list.Columns().AdjustToContents(1, Math.Max(1, n - 1), 8, 34);
        return wb;
    }
}
