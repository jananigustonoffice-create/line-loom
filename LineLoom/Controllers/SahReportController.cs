using System.Globalization;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class SahReportVm
{
    public OrderBookRegion Region { get; set; }
    public DateOnly Month { get; set; }
    public string? Error { get; set; }
    public string? Token { get; set; }
    public SahFile? File { get; set; }
    public List<SahMatch> Matches { get; set; } = new();
}

/// <summary>Upload the monthly SAH report, pick the month, check the match by PO, then fill that month's sewing quantity.</summary>
[Route("OrderBook/{region}/Sah")]
[RequirePermission(Permissions.OrdersEdit)]
public class SahReportController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public SahReportController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    private const string View_ = "~/Views/OrderBook/Sah.cshtml";

    private static string FilePath(Guid token)
    {
        var dir = Path.Combine(Path.GetTempPath(), "lineloom-sah");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, token.ToString("N") + ".xlsx");
    }

    private static bool TryMonth(string? s, out DateOnly month) =>
        DateOnly.TryParseExact(s + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month);

    private static DateOnly LastMonth => new DateOnly(Clock.Today.Year, Clock.Today.Month, 1).AddMonths(-1);

    [HttpGet("")]
    public IActionResult Index(OrderBookRegion region) => View(View_, new SahReportVm { Region = region, Month = LastMonth });

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(50_000_000), RequestFormLimits(MultipartBodyLengthLimit = 50_000_000)]
    public async Task<IActionResult> Upload(OrderBookRegion region, IFormFile? file, string? month)
    {
        var vm = new SahReportVm { Region = region, Month = TryMonth(month, out var m) ? m : LastMonth };
        if (!TryMonth(month, out _)) { vm.Error = "Pick the month."; return View(View_, vm); }
        if (file is null || file.Length == 0 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) { vm.Error = "Choose the Monthly SAH .xlsx file."; return View(View_, vm); }
        var token = Guid.NewGuid();
        await using (var fs = System.IO.File.Create(FilePath(token))) await file.CopyToAsync(fs);
        return RedirectToAction(nameof(Review), new { region = OrderBookRules.Slug(region), token, month });
    }

    [HttpGet("Review")]
    public async Task<IActionResult> Review(OrderBookRegion region, Guid token, string? month)
    {
        var vm = new SahReportVm { Region = region, Month = TryMonth(month, out var m) ? m : LastMonth, Token = token.ToString("N") };
        try
        {
            if (!System.IO.File.Exists(FilePath(token))) throw new InvalidDataException("That upload has expired. Please upload the file again.");
            vm.File = SahReport.Read(FilePath(token), vm.Month);
            vm.Matches = SahReport.Match(vm.File, await BookAsync(region, tracking: false), vm.Month);
        }
        catch (Exception ex) { vm.Error = ex.Message; vm.File = null; }
        return View(View_, vm);
    }

    [HttpPost("Apply")]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = 20000)]
    public async Task<IActionResult> Apply(OrderBookRegion region, Guid token, string month, string[]? sel)
    {
        var back = new { region = OrderBookRules.Slug(region), token, month };
        if (!TryMonth(month, out var m) || !System.IO.File.Exists(FilePath(token))) { TempData["toast_err"] = "That upload has expired. Please upload the file again."; return RedirectToAction(nameof(Index), new { region = OrderBookRules.Slug(region) }); }
        var chosen = (sel ?? Array.Empty<string>()).ToHashSet();
        if (chosen.Count == 0) { TempData["toast_err"] = "Tick at least one PO."; return RedirectToAction(nameof(Review), back); }

        // matched again from the file on the server: nothing typed in the browser is trusted
        var matches = SahReport.Match(SahReport.Read(FilePath(token), m), await BookAsync(region, tracking: true), m);
        var changed = 0; var pcs = 0;
        foreach (var match in matches.Where(x => chosen.Contains(x.Key)))
        {
            foreach (var a in match.Allocations.Where(a => a.Current != a.New))
            {
                var e = a.Entry;
                var before = new { e.MiePo, e.Model, e.Qty, e.ProducedQty };
                var cur = e.Months.FirstOrDefault(x => x.Month == m);
                if (a.New == 0) { if (cur != null) { e.Months.Remove(cur); _db.OrderBookMonths.Remove(cur); } }
                else if (cur != null) cur.Qty = a.New;
                else { cur = new OrderBookMonth { EntryId = e.Id, Entry = e, Month = m, Qty = a.New }; e.Months.Add(cur); _db.OrderBookMonths.Add(cur); }
                e.RecalcProduced();
                _audit.Record("OrderBook", e.Id.ToString(), $"SAH report: sewing {m:MMM yyyy} for MIE PO {e.MiePo} set to {a.New}", "Update",
                    before: before, after: new { e.MiePo, e.Model, e.Qty, e.ProducedQty });
                changed++; pcs += a.New;
            }
        }
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = changed == 0 ? "No changes to save." : $"{changed:N0} order line(s) updated: {pcs:N0} pcs sewn in {m:MMMM yyyy}.";
        return RedirectToAction(nameof(Review), back);
    }

    private async Task<List<OrderBookEntry>> BookAsync(OrderBookRegion region, bool tracking)
    {
        var q = _db.OrderBook.Include(e => e.Months).Where(e => e.Region == region && !e.Cancelled).AsSplitQuery();
        return await (tracking ? q : q.AsNoTracking()).ToListAsync();
    }
}
