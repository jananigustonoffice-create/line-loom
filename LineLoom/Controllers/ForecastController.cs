using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class ForecastVm
{
    public OrderBookRegion Region { get; set; }
    public string Active { get; set; } = "";
    public List<ForecastUpload> Uploads { get; set; } = new();
    public ForecastUpload? Version { get; set; }
    public bool Stitched { get; set; }
    public int Year { get; set; }
    public List<int> Years { get; set; } = new();
    public List<FcMonthRow> Months { get; set; } = new();
    public List<FcCategoryRow> Categories { get; set; } = new();
    public List<FcModelRow> Models { get; set; } = new();
    public int UnknownSmv { get; set; }
    public decimal WorkMonths { get; set; } = 11.5m;
    public string? Q { get; set; }
    public bool Edit { get; set; }
    public DateTime? Since { get; set; }
    public int AddedCount { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
    public int Total { get; set; }
    // upload
    public string? Token { get; set; }
    public string? FileName { get; set; }
    public string? Error { get; set; }
    public List<ForecastSheetInfo> Sheets { get; set; } = new();
    public List<ForecastImportResult>? Results { get; set; }
}

[Route("Forecast")]
public class ForecastController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly ForecastService _svc;
    private readonly AuditService _audit;
    public ForecastController(LineLoomDbContext db, ForecastService svc, AuditService audit) { _db = db; _svc = svc; _audit = audit; }

    private static string Dir { get { var d = Path.Combine(Path.GetTempPath(), "lineloom-forecast"); Directory.CreateDirectory(d); return d; } }
    private static string? PathOf(string? token) => Guid.TryParse(token, out var g) ? Path.Combine(Dir, g.ToString("N") + ".xlsx") : null;
    private string Home(OrderBookRegion r) => "/Forecast/" + OrderBookRules.Slug(r);

    private async Task<ForecastVm> BaseAsync(OrderBookRegion region, string active, Guid? version = null)
    {
        var vm = new ForecastVm { Region = region, Active = active };
        vm.Uploads = await _db.ForecastUploads.AsNoTracking().Where(u => u.Region == region).OrderByDescending(u => u.SnapshotDate).ToListAsync();
        vm.Version = version != null ? vm.Uploads.FirstOrDefault(u => u.Id == version) : vm.Uploads.FirstOrDefault();
        vm.WorkMonths = await _svc.WorkMonthsAsync(region);
        return vm;
    }

    [HttpGet("")]
    public IActionResult Index() => Redirect("/Forecast/SL");

    // ---------------------------------------------------------------- Forecast vs Actual
    [HttpGet("{region}")]
    public async Task<IActionResult> Overview(OrderBookRegion region, int? year, Guid? version)
    {
        var vm = await BaseAsync(region, "vs", version);
        vm.Year = year ?? DateTime.Today.Year;
        vm.Years = await _svc.YearsAsync(region); if (!vm.Years.Contains(vm.Year)) { vm.Years.Add(vm.Year); vm.Years.Sort(); }
        vm.Stitched = version == null;
        vm.Months = await _svc.MonthsAsync(region, vm.Year, version);
        return View("Overview", vm);
    }

    [HttpPost("{region}/Budget")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveBudget(OrderBookRegion region, int year, string[]? minutes)
    {
        minutes ??= Array.Empty<string>();
        var existing = await _db.ForecastBudgets.Where(b => b.Region == region && b.Month.Year == year).ToListAsync();
        for (var m = 1; m <= 12 && m <= minutes.Length; m++)
        {
            var month = new DateOnly(year, m, 1);
            var row = existing.FirstOrDefault(b => b.Month == month);
            var ok = decimal.TryParse((minutes[m - 1] ?? "").Replace(",", "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) && v >= 0;
            if (!ok || (minutes[m - 1] ?? "").Trim().Length == 0) { if (row != null) _db.ForecastBudgets.Remove(row); continue; }
            if (row == null) _db.ForecastBudgets.Add(new ForecastBudget { Region = region, Month = month, Minutes = v }); else row.Minutes = v;
        }
        _audit.Record("Forecast", null, $"Forecast budget {year} saved ({OrderBookRules.Slug(region)})", "Update");
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = $"Budget {year} saved.";
        return Redirect($"{Home(region)}?year={year}");
    }

    // ---------------------------------------------------------------- Category demand and lines needed
    [HttpGet("{region}/Categories")]
    public async Task<IActionResult> Categories(OrderBookRegion region, Guid? version)
    {
        var vm = await BaseAsync(region, "cat", version);
        if (vm.Version != null) { var r = await _svc.CategoriesAsync(region, vm.Version); vm.Categories = r.Rows; vm.UnknownSmv = r.Unknown; }
        return View("Categories", vm);
    }

    [HttpPost("{region}/CategoryPlan")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePlans(OrderBookRegion region, Guid? version, decimal? workMonths, int[]? cat, string[]? output, string[]? lines, string[]? backup, string[]? based, string[]? note)
    {
        if (workMonths is > 0 and <= 12)
        {
            var s = await _db.ForecastSettings.FirstOrDefaultAsync(x => x.Region == region);
            if (s == null) _db.ForecastSettings.Add(new ForecastSetting { Region = region, WorkMonths = workMonths.Value }); else s.WorkMonths = workMonths.Value;
        }
        cat ??= Array.Empty<int>();
        string At(string[]? a, int i) => a != null && i < a.Length ? (a[i] ?? "").Trim() : "";
        var plans = await _db.ForecastCategoryPlans.Where(p => p.Region == region).ToListAsync();
        for (var i = 0; i < cat.Length; i++)
        {
            decimal? o = decimal.TryParse(At(output, i).Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var ov) && ov > 0 ? ov : null;
            string? N(string s, int max) => s.Length == 0 ? null : s.Length > max ? s[..max] : s;
            var empty = o == null && At(lines, i).Length == 0 && At(backup, i).Length == 0 && At(based, i).Length == 0 && At(note, i).Length == 0;
            var p = plans.FirstOrDefault(x => x.CategoryNumber == cat[i]);
            if (empty) { if (p != null) _db.ForecastCategoryPlans.Remove(p); continue; }
            if (p == null) { p = new ForecastCategoryPlan { Region = region, CategoryNumber = cat[i] }; _db.ForecastCategoryPlans.Add(p); }
            p.OutputPerLine = o; p.Lines = N(At(lines, i), 120); p.BackupLine = N(At(backup, i), 120); p.BasedModel = N(At(based, i), 60); p.Note = N(At(note, i), 300);
        }
        _audit.Record("Forecast", null, $"Forecast line plan saved ({OrderBookRules.Slug(region)})", "Update");
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = "Line plan saved.";
        return Redirect($"{Home(region)}/Categories" + (version != null ? "?version=" + version : ""));
    }

    // ---------------------------------------------------------------- Models (the buyer forecast lines)
    [HttpGet("{region}/Models")]
    public async Task<IActionResult> Models(OrderBookRegion region, Guid? version, string? q, int page = 1, string? edit = null, DateTime? since = null)
    {
        var vm = await BaseAsync(region, "models", version);
        vm.Edit = (edit == "1" || string.Equals(edit, "true", StringComparison.OrdinalIgnoreCase)) && (User.HasClaim("perm", "*") || User.HasClaim("perm", "orders.edit"));
        if (vm.Version != null)
        {
            var all = await _svc.ModelsAsync(region, vm.Version);
            vm.UnknownSmv = all.Count(m => m.Smv == 0);
            if (vm.Edit)
            {
                vm.Since = since?.ToUniversalTime();
                all = all.OrderByDescending(m => vm.Since != null && m.Line.CreatedAt >= vm.Since).ThenBy(m => m.Line.Model, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Line.Quality).ThenBy(m => m.Line.Colour).ToList();
                vm.AddedCount = vm.Since == null ? 0 : all.Count(m => m.Line.CreatedAt >= vm.Since);
            }
            if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim(); all = all.Where(m => m.Line.Model.Contains(t, StringComparison.OrdinalIgnoreCase) || (m.Line.Quality ?? "").Contains(t, StringComparison.OrdinalIgnoreCase) || (m.Line.Colour ?? "").Contains(t, StringComparison.OrdinalIgnoreCase) || (t.All(char.IsDigit) && m.Category.ToString() == t)).ToList(); }
            vm.Q = q; vm.Total = all.Count; vm.Page = Math.Clamp(page, 1, Math.Max(1, (all.Count + vm.PageSize - 1) / vm.PageSize));
            vm.Models = all.Skip((vm.Page - 1) * vm.PageSize).Take(vm.PageSize).ToList();
            var cats = await _svc.CategoryNamesAsync(); ViewBag.CatNames = cats;
        }
        return View("Models", vm);
    }

    // ---------------------------------------------------------------- Enter / change the forecast in the system
    private async Task RecountAsync(ForecastUpload up)
    {
        var q = _db.ForecastLines.Where(l => l.UploadId == up.Id);
        up.LineCount = await q.CountAsync();
        up.TotalPcs = await q.SumAsync(l => (long)(l.M1 + l.M2 + l.M3 + l.M4 + l.M5 + l.M6 + l.M7 + l.M8 + l.M9 + l.M10 + l.M11 + l.M12 + l.M13 + l.M14 + l.M15 + l.M16 + l.M17 + l.M18 + l.M19 + l.M20 + l.M21 + l.M22 + l.M23 + l.M24));
    }

    private static DateOnly? ParseMonth(string? t)
        => !string.IsNullOrWhiteSpace(t) && DateOnly.TryParse(t.Trim() + (t.Trim().Length == 7 ? "-01" : ""), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? ForecastService.Month1(d) : null;
    private static int MonthsBetween(DateOnly first, DateOnly last) => (last.Year - first.Year) * 12 + last.Month - first.Month + 1;

    /// <summary>A new buyer forecast typed in the system: choose the first and the last month; start blank or from an earlier forecast (quantities stay under their month).</summary>
    [HttpPost("{region}/NewVersion")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NewVersion(OrderBookRegion region, string? snapshot, string? firstMonth, string? lastMonth, Guid? copyFrom)
    {
        var snap = DateOnly.TryParse(snapshot, CultureInfo.InvariantCulture, DateTimeStyles.None, out var sd) ? sd : DateOnly.FromDateTime(DateTime.Today);
        var first = ParseMonth(firstMonth) ?? ForecastService.Month1(snap).AddMonths(4);
        var last = ParseMonth(lastMonth) ?? first.AddMonths(11);
        var count = MonthsBetween(first, last);
        if (count < 1 || count > ForecastUpload.MaxMonths)
        { TempData["toast_err"] = count < 1 ? "The last month must not be before the first month." : $"A forecast can cover up to {ForecastUpload.MaxMonths} months."; return Redirect($"{Home(region)}/Models"); }
        if (await _db.ForecastUploads.AnyAsync(u => u.Region == region && u.SnapshotDate == snap))
        { TempData["toast_err"] = $"A forecast of {snap:dd-MMM-yyyy} already exists - open it, or pick another date."; return Redirect($"{Home(region)}/Models"); }
        var up = new ForecastUpload { Region = region, Name = $"Buyer forecast {snap:yyyy-MM-dd}", SnapshotDate = snap, FirstMonth = first, MonthCount = count, SourceFile = "Entered in the system" };
        if (copyFrom != null)
        {
            var src = await _db.ForecastUploads.AsNoTracking().FirstOrDefaultAsync(u => u.Id == copyFrom && u.Region == region);
            if (src != null)
            {
                var d = (first.Year - src.FirstMonth.Year) * 12 + first.Month - src.FirstMonth.Month;
                foreach (var l in await _db.ForecastLines.AsNoTracking().Where(l => l.UploadId == src.Id).ToListAsync())
                {
                    var n = new ForecastLine { Upload = up, Model = l.Model, Quality = l.Quality, Colour = l.Colour, FileSmv = l.FileSmv, FileCategory = l.FileCategory };
                    var m = new int[ForecastUpload.MaxMonths]; for (var j = 0; j < count; j++) { var k = j + d; m[j] = k >= 0 && k < src.MonthCount ? l.Months[k] : 0; }
                    n.SetMonths(m); if (n.Pcs > 0) up.Lines.Add(n);
                }
            }
        }
        up.LineCount = up.Lines.Count; up.TotalPcs = up.Lines.Sum(l => (long)l.Pcs);
        _db.ForecastUploads.Add(up);
        _audit.Record("Forecast", up.Id.ToString(), $"Buyer forecast {snap:dd-MMM-yyyy} created ({OrderBookRules.Slug(region)}): {first:MMM yy} - {last:MMM yy}", "Create");
        await _db.SaveChangesAsync();
        return Redirect($"{Home(region)}/Models?version={up.Id}&edit=1");
    }

    /// <summary>One click: today's forecast = the latest one rolled forward by a month, opened for typing.</summary>
    [HttpPost("{region}/NextMonth")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NextMonth(OrderBookRegion region)
    {
        var all = await _db.ForecastUploads.AsNoTracking().Where(u => u.Region == region).ToListAsync();
        if (all.Count == 0) return Redirect($"{Home(region)}/Models");
        var latest = all.OrderByDescending(u => u.FirstMonth).ThenByDescending(u => u.SnapshotDate).First();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var snap = today;
        while (all.Any(u => u.SnapshotDate == snap)) snap = snap.AddDays(1);        // a second forecast on the same day gets the next free date
        var first = latest.FirstMonth.AddMonths(1);
        var up = new ForecastUpload { Region = region, Name = $"Buyer forecast {snap:yyyy-MM-dd}", SnapshotDate = snap, FirstMonth = first, MonthCount = latest.MonthCount, SourceFile = "Entered in the system" };
        foreach (var l in await _db.ForecastLines.AsNoTracking().Where(l => l.UploadId == latest.Id).ToListAsync())
        {
            var n = new ForecastLine { Upload = up, Model = l.Model, Quality = l.Quality, Colour = l.Colour, FileSmv = l.FileSmv, FileCategory = l.FileCategory };
            var m = new int[ForecastUpload.MaxMonths]; for (var j = 0; j < latest.MonthCount - 1; j++) m[j] = l.Months[j + 1];
            n.SetMonths(m); if (n.Pcs > 0) up.Lines.Add(n);
        }
        up.LineCount = up.Lines.Count; up.TotalPcs = up.Lines.Sum(l => (long)l.Pcs);
        _db.ForecastUploads.Add(up);
        _audit.Record("Forecast", up.Id.ToString(), $"Next month added ({OrderBookRules.Slug(region)}): forecast now starts {first:MMM yyyy}", "Create");
        await _db.SaveChangesAsync();
        return Redirect($"{Home(region)}/Models?version={up.Id}&edit=1&hl=1");
    }

    /// <summary>Change the dates of a forecast. The quantities stay under their month; months that would be cut off must be empty.</summary>
    [HttpPost("{region}/EditVersion")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditVersion(OrderBookRegion region, Guid id, string? snapshot, string? firstMonth, string? lastMonth)
    {
        var up = await _db.ForecastUploads.FirstOrDefaultAsync(u => u.Id == id && u.Region == region);
        if (up == null) return NotFound();
        string Back() => $"{Home(region)}/Models?version={id}&edit=1";
        if (DateOnly.TryParse(snapshot, CultureInfo.InvariantCulture, DateTimeStyles.None, out var sd) && sd != up.SnapshotDate)
        {
            if (await _db.ForecastUploads.AnyAsync(u => u.Region == region && u.SnapshotDate == sd && u.Id != id)) { TempData["toast_err"] = $"A forecast of {sd:dd-MMM-yyyy} already exists."; return Redirect(Back()); }
            up.SnapshotDate = sd; up.Name = $"Buyer forecast {sd:yyyy-MM-dd}";
        }
        var first = ParseMonth(firstMonth) ?? up.FirstMonth; var last = ParseMonth(lastMonth) ?? up.LastMonth;
        var count = MonthsBetween(first, last);
        if (count < 1 || count > ForecastUpload.MaxMonths) { TempData["toast_err"] = count < 1 ? "The last month must not be before the first month." : $"A forecast can cover up to {ForecastUpload.MaxMonths} months."; return Redirect(Back()); }
        if (first != up.FirstMonth || count != up.MonthCount)
        {
            var lines = await _db.ForecastLines.Where(l => l.UploadId == up.Id).ToListAsync();
            var cut = new SortedSet<DateOnly>();
            var remapped = new List<(ForecastLine L, int[] M)>();
            foreach (var l in lines)
            {
                var m = new int[ForecastUpload.MaxMonths];
                for (var i = 0; i < up.MonthCount; i++)
                {
                    var q = l.Months[i]; if (q == 0) continue;
                    var cal = up.FirstMonth.AddMonths(i); var ni = MonthsBetween(first, cal) - 1;
                    if (ni < 0 || ni >= count) cut.Add(cal); else m[ni] = q;
                }
                remapped.Add((l, m));
            }
            if (cut.Count > 0) { TempData["toast_err"] = $"These months still have quantities and would be cut off: {string.Join(", ", cut.Take(6).Select(c => c.ToString("MMM yy", CultureInfo.InvariantCulture)))}. Clear them first or choose a wider range."; return Redirect(Back()); }
            foreach (var (l, m) in remapped) l.SetMonths(m);
            up.FirstMonth = first; up.MonthCount = count;
        }
        _audit.Record("Forecast", up.Id.ToString(), $"Buyer forecast {up.SnapshotDate:dd-MMM-yyyy} range {up.FirstMonth:MMM yy} - {up.LastMonth:MMM yy} ({OrderBookRules.Slug(region)})", "Update");
        await _db.SaveChangesAsync();
        TempData["toast_ok"] = "Forecast dates saved.";
        return Redirect(Back());
    }

    /// <summary>Add or change one line (model / quality / colour and the monthly quantities). Called as the planner types.</summary>
    [HttpPost("{region}/SaveLine")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveLine(OrderBookRegion region, Guid version, Guid? id, string? model, string? quality, string? colour, string[]? m)
    {
        var up = await _db.ForecastUploads.FirstOrDefaultAsync(u => u.Id == version && u.Region == region);
        if (up == null) return NotFound();
        model = (model ?? "").Trim();
        if (model.Length < 2 || model.Length > 60) return BadRequest(new { error = "Type the model (2 to 60 characters)." });
        var months = new int[ForecastUpload.MaxMonths];
        for (var i = 0; i < up.MonthCount; i++)
        {
            var t = i < (m?.Length ?? 0) ? (m![i] ?? "").Replace(",", "").Trim() : "";
            if (t.Length == 0 || t == "-") continue;
            if (!decimal.TryParse(t, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) || v < 0) return BadRequest(new { error = $"Month {i + 1}: '{t}' is not a quantity." });
            months[i] = (int)Math.Round(v);
        }
        ForecastLine? l = null;
        if (id != null) { l = await _db.ForecastLines.FirstOrDefaultAsync(x => x.Id == id && x.UploadId == up.Id); if (l == null) return NotFound(); }
        else { l = new ForecastLine { UploadId = up.Id }; _db.ForecastLines.Add(l); }
        string? N(string? x, int max) { x = (x ?? "").Trim(); return x.Length == 0 ? null : x.Length > max ? x[..max] : x; }
        l.Model = model; l.Quality = N(quality, 60); l.Colour = N(colour, 60); l.SetMonths(months);
        await _db.SaveChangesAsync();
        await RecountAsync(up);
        _audit.Record("Forecast", l.Id.ToString(), $"Forecast {up.SnapshotDate:dd-MMM-yy} ({OrderBookRules.Slug(region)}): {(id == null ? "added" : "changed")} model {model}", id == null ? "Create" : "Update");
        await _db.SaveChangesAsync();
        return Json(new { id = l.Id, pcs = l.Pcs, total = up.TotalPcs, count = up.LineCount, since = l.CreatedAt.AddSeconds(-1).ToString("o") });
    }

    [HttpPost("{region}/DeleteLine")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteLine(OrderBookRegion region, Guid version, Guid id)
    {
        var up = await _db.ForecastUploads.FirstOrDefaultAsync(u => u.Id == version && u.Region == region);
        var l = up == null ? null : await _db.ForecastLines.FirstOrDefaultAsync(x => x.Id == id && x.UploadId == up.Id);
        if (up == null || l == null) return NotFound();
        _audit.Record("Forecast", l.Id.ToString(), $"Forecast {up.SnapshotDate:dd-MMM-yy} ({OrderBookRules.Slug(region)}): removed model {l.Model}", "Delete");
        _db.ForecastLines.Remove(l); await _db.SaveChangesAsync();
        await RecountAsync(up); await _db.SaveChangesAsync();
        return Json(new { total = up.TotalPcs, count = up.LineCount });
    }

    /// <summary>Paste rows copied from Excel: Model, Quality, Colour, then the monthly quantities (tab separated).</summary>
    [HttpPost("{region}/PasteLines")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueLengthLimit = 20_000_000)]
    public async Task<IActionResult> PasteLines(OrderBookRegion region, Guid version, string? text)
    {
        var up = await _db.ForecastUploads.FirstOrDefaultAsync(u => u.Id == version && u.Region == region);
        if (up == null) return NotFound();
        var since = DateTime.UtcNow.AddSeconds(-2);
        int added = 0, skipped = 0;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var cells = raw.TrimEnd('\r').Split('\t');
            if (cells.Length < 4) { if (raw.Trim().Length > 0) skipped++; continue; }
            var model = cells[0].Trim();
            if (model.Length < 2 || model.Length > 60 || !model.Any(char.IsDigit)) { skipped++; continue; }     // header rows, totals
            var months = new int[ForecastUpload.MaxMonths]; var any = false;
            for (var i = 0; i < up.MonthCount && 3 + i < cells.Length; i++)
                if (decimal.TryParse(cells[3 + i].Replace(",", "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) && v > 0) { months[i] = (int)Math.Round(v); any = true; }
            if (!any) { skipped++; continue; }
            string? N(string x, int max) { x = x.Trim(); return x.Length == 0 ? null : x.Length > max ? x[..max] : x; }
            var l = new ForecastLine { UploadId = up.Id, Model = model, Quality = N(cells[1], 60), Colour = N(cells[2], 60) };
            l.SetMonths(months); _db.ForecastLines.Add(l); added++;
        }
        await _db.SaveChangesAsync();
        await RecountAsync(up);
        _audit.Record("Forecast", up.Id.ToString(), $"Forecast {up.SnapshotDate:dd-MMM-yy} ({OrderBookRules.Slug(region)}): {added} lines pasted", "Import");
        await _db.SaveChangesAsync();
        TempData[added > 0 ? "toast_ok" : "toast_err"] = added > 0 ? $"{added:N0} lines added" + (skipped > 0 ? $" ({skipped:N0} rows skipped)." : ".") : "Nothing to add. Paste rows with Model, Quality, Colour and the monthly quantities.";
        return Redirect($"{Home(region)}/Models?version={up.Id}&edit=1" + (added > 0 ? "&since=" + Uri.EscapeDataString(since.ToString("o")) : ""));
    }

    // ---------------------------------------------------------------- Upload the buyer forecast
    [HttpGet("{region}/Upload")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Upload(OrderBookRegion region) => View("Upload", await BaseAsync(region, "upload"));

    [HttpPost("{region}/Upload")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(100_000_000), RequestFormLimits(MultipartBodyLengthLimit = 100_000_000)]
    public async Task<IActionResult> UploadScan(OrderBookRegion region, IFormFile? file)
    {
        var vm = await BaseAsync(region, "upload");
        if (file is null || file.Length == 0 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) { vm.Error = "Choose an .xlsx workbook."; return View("Upload", vm); }
        foreach (var old in Directory.GetFiles(Dir, "*.xlsx").Where(p => System.IO.File.GetLastWriteTimeUtc(p) < DateTime.UtcNow.AddDays(-1)))
            try { System.IO.File.Delete(old); } catch (IOException) { }
        var token = Guid.NewGuid().ToString("N"); var path = PathOf(token)!;
        await using (var fs = System.IO.File.Create(path)) await file.CopyToAsync(fs);
        try { vm.Sheets = await Task.Run(() => _svc.Scan(path, file.FileName)); }
        catch (Exception ex) { System.IO.File.Delete(path); vm.Error = "The workbook could not be read: " + ex.Message; return View("Upload", vm); }
        if (!vm.Sheets.Any(s => s.Importable)) { vm.Error = "No buyer forecast sheet found. The sheet needs a column headed M (model) and the monthly ETD date columns."; return View("Upload", vm); }
        vm.Token = token; vm.FileName = Path.GetFileName(file.FileName);
        return View("Upload", vm);
    }

    [HttpPost("{region}/UploadRun")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(100_000_000), RequestFormLimits(MultipartBodyLengthLimit = 100_000_000, ValueCountLimit = 5000)]
    public async Task<IActionResult> UploadRun(OrderBookRegion region, string token, string fileName, string[]? sheet, string[]? snapshot, string[]? selected, string[]? fcYear)
    {
        var vm = await BaseAsync(region, "upload");
        var path = PathOf(token);
        if (path is null || !System.IO.File.Exists(path)) { vm.Error = "That upload has expired. Please upload the workbook again."; return View("Upload", vm); }
        var chosen = new List<ForecastSheetChoice>();
        for (var i = 0; i < (sheet?.Length ?? 0); i++)
        {
            if (selected == null || !selected.Contains(sheet![i])) continue;
            var d = i < (snapshot?.Length ?? 0) && DateOnly.TryParse(snapshot![i], CultureInfo.InvariantCulture, DateTimeStyles.None, out var dd) ? dd : DateOnly.FromDateTime(DateTime.Today);
            int? y = i < (fcYear?.Length ?? 0) && int.TryParse(fcYear![i], out var yy) && yy is >= 2020 and <= 2060 ? yy : null;
            chosen.Add(new(sheet[i], d, y));
        }
        if (chosen.Count == 0) { vm.Error = "Tick at least one sheet."; vm.Token = token; vm.FileName = fileName; vm.Sheets = await Task.Run(() => _svc.Scan(path, fileName)); return View("Upload", vm); }
        try { vm.Results = await Task.Run(() => _svc.ImportAsync(region, path, fileName, chosen)); }
        catch (Exception ex) { vm.Error = "Import failed: " + ex.Message; return View("Upload", vm); }
        try { System.IO.File.Delete(path); } catch (IOException) { }
        vm.FileName = fileName;
        vm = await RefreshAsync(vm);
        return View("Upload", vm);
    }

    private async Task<ForecastVm> RefreshAsync(ForecastVm vm)
    {
        vm.Uploads = await _db.ForecastUploads.AsNoTracking().Where(u => u.Region == vm.Region).OrderByDescending(u => u.SnapshotDate).ToListAsync();
        return vm;
    }

    [HttpPost("{region}/DeleteVersion")]
    [RequirePermission(Permissions.OrdersEdit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteVersion(OrderBookRegion region, Guid id, string? back)
    {
        var up = await _db.ForecastUploads.FirstOrDefaultAsync(u => u.Id == id && u.Region == region);
        if (up != null)
        {
            _audit.Record("Forecast", up.Id.ToString(), $"Buyer forecast {up.SnapshotDate:dd-MMM-yyyy} deleted ({OrderBookRules.Slug(region)})", "Delete");
            _db.ForecastUploads.Remove(up); await _db.SaveChangesAsync();
            TempData["toast_ok"] = $"Forecast of {up.SnapshotDate:dd-MMM-yyyy} deleted.";
        }
        return Redirect($"{Home(region)}/{(back == "models" ? "Models" : "Upload")}");
    }

    // ---------------------------------------------------------------- Excel
    [HttpGet("{region}/Export")]
    public async Task<IActionResult> Export(OrderBookRegion region, string kind, int? year, Guid? version)
    {
        using var wb = new XLWorkbook();
        void Head(IXLWorksheet ws, string[] h) { for (var i = 0; i < h.Length; i++) { var c = ws.Cell(1, i + 1); c.Value = h[i]; c.Style.Font.Bold = true; c.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8ECF8"); } ws.SheetView.FreezeRows(1); }
        if (kind == "categories")
        {
            var up = version != null ? await _db.ForecastUploads.FirstOrDefaultAsync(u => u.Id == version && u.Region == region) : await _db.ForecastUploads.Where(u => u.Region == region).OrderByDescending(u => u.SnapshotDate).FirstOrDefaultAsync();
            if (up == null) return NotFound();
            var (rows, _, _) = await _svc.CategoriesAsync(region, up);
            var ws = wb.AddWorksheet("Category demand");
            var months = Enumerable.Range(0, up.MonthCount).Select(i => up.FirstMonth.AddMonths(i).ToString("MMM yy", CultureInfo.InvariantCulture)).ToArray();
            Head(ws, new[] { "Category", "Name", "FC pcs", "FC SMV (min)", "Average SMV", "Demand / month", "Output per line", "How many lines", "Which lines", "Backup line", "Based model", "Note" }.Concat(months).ToArray());
            var r = 2;
            foreach (var c in rows)
            {
                ws.Cell(r, 1).Value = c.Category; ws.Cell(r, 2).Value = c.Name; ws.Cell(r, 3).Value = c.Pcs; ws.Cell(r, 4).Value = Math.Round(c.Min, 0); ws.Cell(r, 5).Value = Math.Round(c.AvgSmv, 2);
                ws.Cell(r, 6).Value = Math.Round(c.Demand, 0); if (c.Output != null) ws.Cell(r, 7).Value = c.Output; if (c.LinesNeeded != null) ws.Cell(r, 8).Value = Math.Round(c.LinesNeeded.Value, 2);
                ws.Cell(r, 9).Value = c.Lines; ws.Cell(r, 10).Value = c.Backup; ws.Cell(r, 11).Value = c.BasedModel ?? c.TopModel; ws.Cell(r, 12).Value = c.Note;
                for (var i = 0; i < up.MonthCount; i++) ws.Cell(r, 13 + i).Value = Math.Round(c.MonthMin[i], 0);
                r++;
            }
            ws.Columns().AdjustToContents();
        }
        else
        {
            var y = year ?? DateTime.Today.Year; var months = await _svc.MonthsAsync(region, y, version);
            var ws = wb.AddWorksheet("Forecast vs Actual " + y);
            Head(ws, new[] { "Month", "Budget (min)", "Forecast pcs", "Forecast (min)", "Forecast from", "Received pcs", "Received (min)", "Received % of forecast", "Booked for delivery (min)", "Produced (min)", "Produced % of forecast" });
            var r = 2;
            foreach (var m in months)
            {
                ws.Cell(r, 1).Value = m.Month.ToString("MMM yyyy", CultureInfo.InvariantCulture); if (m.Budget != null) ws.Cell(r, 2).Value = m.Budget; ws.Cell(r, 3).Value = m.FcPcs; ws.Cell(r, 4).Value = Math.Round(m.FcMin, 0);
                ws.Cell(r, 5).Value = m.FcSnapshot?.ToString("dd-MMM-yy", CultureInfo.InvariantCulture); ws.Cell(r, 6).Value = m.RecPcs; ws.Cell(r, 7).Value = Math.Round(m.RecMin, 0);
                if (m.FcMin > 0) { ws.Cell(r, 8).Value = Math.Round(m.RecMin / m.FcMin, 4); ws.Cell(r, 11).Value = Math.Round(m.ProdMin / m.FcMin, 4); }
                ws.Cell(r, 9).Value = Math.Round(m.BookedMin, 0); ws.Cell(r, 10).Value = Math.Round(m.ProdMin, 0); r++;
            }
            ws.Column(8).Style.NumberFormat.Format = "0.0%"; ws.Column(11).Style.NumberFormat.Format = "0.0%";
            ws.Columns().AdjustToContents();
        }
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Forecast-{OrderBookRules.Slug(region)}-{kind}-{DateTime.Today:yyyyMMdd}.xlsx");
    }
}
