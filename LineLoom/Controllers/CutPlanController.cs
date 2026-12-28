using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

/// <summary>One row of the cutting tracker as typed; only changed rows are sent.</summary>
public class CutEntry
{
    public int? CutQty { get; set; }
    public int? SentQty { get; set; }
    public int? ReceivedQty { get; set; }
    public int? InputQty { get; set; }
    public bool FabricReady { get; set; }
    public bool MarkerReady { get; set; }
    public string? TransferRef { get; set; }
    public string? TransferFactory { get; set; }
    public string? TransferLine { get; set; }
    public string? CutRemark { get; set; }
    public DateOnly? Feed { get; set; }
    public DateOnly? FeedWas { get; set; }
    public DateOnly? Recovery { get; set; }
    public DateOnly? CutDone { get; set; }
    public DateOnly? SentOn { get; set; }
    public DateOnly? ReceivedOn { get; set; }
    public string? Owner { get; set; }
}

public class MaterialEntry
{
    public DateOnly? MarkerPlan { get; set; }
    public string? FabricNote1 { get; set; }
    public string? FabricNote2 { get; set; }
    public string? TrimNote { get; set; }
}

/// <summary>Save, Excel download and schedule upload of the Cut Plan tab.</summary>
[Route("CutPlan")]
public class CutPlanController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public CutPlanController(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    private static string? Cut(string? s, int max) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s; }

    private async Task<(PlanLine Line, List<PlanLine> Factory)?> FactoryAsync(Guid lineId, bool tracked = false)
    {
        var line = await _db.PlanLines.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lineId);
        if (line == null) return null;
        var query = _db.PlanLines.Where(l => l.Region == line.Region && l.Factory == line.Factory).Include(l => l.Rows).AsSplitQuery();
        return (line, await (tracked ? query : query.AsNoTracking()).ToListAsync());
    }

    private IActionResult Back(PlanLine line) => Redirect($"/CutTracker/{OrderBookRules.Slug(line.Region)}?line={line.Id}");

    [HttpPost("Save")]
    [RequirePermission(Permissions.OrdersEdit)]
    [RequestFormLimits(ValueCountLimit = 50000)]
    public async Task<IActionResult> Save(Guid lineId, Dictionary<Guid, CutEntry> rows)
    {
        if (await FactoryAsync(lineId, tracked: true) is not { } f) return NotFound();
        var existing = f.Factory.SelectMany(l => l.Rows).ToDictionary(r => r.Id);
        var changed = 0;
        foreach (var (id, e) in rows)
        {
            // a row posted without its hidden feed date is incomplete: saving it would empty the order's counts
            if (e.FeedWas == null || !existing.TryGetValue(id, out var r)) continue;
            r.CutQty = Math.Max(0, e.CutQty ?? 0); r.InputQty = Math.Max(0, e.InputQty ?? 0);
            // the sent and received boxes are only on the screen of a factory that is cut elsewhere
            if (e.SentQty != null) r.SentQty = Math.Max(0, e.SentQty.Value);
            if (e.ReceivedQty != null) r.ReceivedQty = Math.Max(0, e.ReceivedQty.Value);
            // an unchanged tick is not stored: fabric stays "as the line plan says"
            var fabricPlan = r.Fab?.Trim().StartsWith("ok", StringComparison.OrdinalIgnoreCase) == true;
            if (e.FabricReady != (r.FabricReady ?? fabricPlan)) r.FabricReady = e.FabricReady;
            r.MarkerReady = e.MarkerReady;
            r.TransferRef = Cut(e.TransferRef, 60); r.TransferFactory = Cut(e.TransferFactory, 100); r.TransferLine = Cut(e.TransferLine, 100); r.CutRemark = Cut(e.CutRemark, 300);
            // a changed date is fixed on the order; an emptied one goes back to the line plan's Input date
            if (e.Feed != e.FeedWas) r.FeedDate = e.Feed;
            r.RecoveryDate = e.Recovery;
            r.CutOwner = Cut(e.Owner, 100);
            // the day a step is complete: typed, or today when the pieces have just reached the order quantity
            r.CutDoneDate = e.CutDone ?? (r.CutDoneDate == null && r.CutQty >= r.Qty ? Today : null);
            if (e.SentOn != null || e.ReceivedOn != null || r.SentQty > 0 || r.ReceivedQty > 0)
            {
                r.SentDate = e.SentOn ?? (r.SentDate == null && r.SentQty >= r.Qty ? Today : null);
                r.ReceivedDate = e.ReceivedOn ?? (r.ReceivedDate == null && r.ReceivedQty >= r.Qty ? Today : null);
            }
            if (_db.Entry(r).State == EntityState.Modified) changed++;
        }
        if (changed > 0) _audit.Record("LinePlan", lineId.ToString(), $"Cut tracker: {changed} order(s)", "Update");
        await _db.SaveChangesAsync();
        this.Success(changed == 0 ? "Nothing changed." : $"{changed} order(s) updated.");
        return Back(f.Line);
    }

    // ---------------------------------------------------------------- upload of a cutting schedule: feed dates by PO
    /// <summary>Where the cutting of this factory is done: empty when it is cut in the factory itself.</summary>
    [HttpPost("SetCutAt")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> SetCutAt(Guid lineId, string? cutAt)
    {
        if (await FactoryAsync(lineId, tracked: true) is not { } f) return NotFound();
        var place = Cut(cutAt, 100) ?? "";
        foreach (var l in f.Factory) l.CutAt = place;
        _audit.Record("LinePlan", lineId.ToString(), place == "" ? $"{f.Line.Factory} is cut in the factory itself" : $"{f.Line.Factory} is cut at {place}", "Update");
        await _db.SaveChangesAsync();
        this.Success(place == "" ? $"{f.Line.Factory} cuts in its own factory." : $"{f.Line.Factory} is cut at {place}. Dispatch and receipt are now tracked.");
        return Back(f.Line);
    }

    [HttpPost("SaveMaterials")]
    [RequirePermission(Permissions.OrdersEdit)]
    [RequestFormLimits(ValueCountLimit = 50000)]
    public async Task<IActionResult> SaveMaterials(Guid lineId, Dictionary<Guid, MaterialEntry> rows)
    {
        if (await FactoryAsync(lineId, tracked: true) is not { } f) return NotFound();
        var existing = f.Factory.SelectMany(l => l.Rows).ToDictionary(r => r.Id);
        var changed = 0;
        foreach (var (id, e) in rows)
        {
            if (!existing.TryGetValue(id, out var r)) continue;
            r.MarkerPlan = e.MarkerPlan; r.FabricNote1 = Cut(e.FabricNote1, 200); r.FabricNote2 = Cut(e.FabricNote2, 200); r.TrimNote = Cut(e.TrimNote, 200);
            if (_db.Entry(r).State == EntityState.Modified) changed++;
        }
        if (changed > 0) _audit.Record("LinePlan", lineId.ToString(), $"Cut tracker materials: {changed} order(s)", "Update");
        await _db.SaveChangesAsync();
        this.Success(changed == 0 ? "Nothing changed." : $"{changed} order(s) updated.");
        return Back(f.Line);
    }

    /// <summary>The buyer's size file (Order_no, Size, Qty: one row per PO and size). A PO in the file replaces its earlier sizes; other POs are kept.</summary>
    [HttpPost("UploadSizes")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> UploadSizes(Guid lineId, IFormFile? file)
    {
        if (await FactoryAsync(lineId) is not { } f) return NotFound();
        IActionResult Stop(string message) { this.Fail(message); return Back(f.Line); }
        if (file == null || file.Length == 0 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return Stop("Choose the size file as an .xlsx file.");
        if (file.Length > 20_000_000) return Stop("The file is larger than 20 MB.");

        var temp = Path.GetTempFileName();
        List<XlsxGrid> sheets;
        try
        {
            await using (var stream = System.IO.File.Create(temp)) await file.CopyToAsync(stream);
            sheets = XlsxGrid.Read(temp);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            return Stop("The file could not be read as an Excel workbook. Nothing was saved.");
        }
        finally { System.IO.File.Delete(temp); }

        static string Key(object? v) => new string((v?.ToString() ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        static string? Text(object? v) => v switch { double n => n.ToString("0.##", CultureInfo.InvariantCulture), _ => v?.ToString()?.Trim() is { Length: > 0 } t ? t : null };
        var read = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
        {
            int Col(params string[] names) => Enumerable.Range(1, sheet.LastColumn).FirstOrDefault(c => names.Contains(Key(sheet[1, c])));
            int po = Col("orderno", "miepo", "po"), size = Col("size", "storlek"), qty = Col("qty", "kvantitet");
            if (po == 0 || size == 0 || qty == 0) continue;
            for (var row = 2; row <= sheet.LastRow; row++)
            {
                double? q = sheet[row, qty] switch { double n => n, string t when double.TryParse(t, NumberStyles.Any, CultureInfo.InvariantCulture, out var n) => n, _ => null };
                if (Text(sheet[row, po]) is not { Length: <= 40 } number || Text(sheet[row, size]) is not { } s || q == null) continue;
                if (!read.TryGetValue(number, out var sizes)) read[number] = sizes = new(StringComparer.OrdinalIgnoreCase);
                s = s.ToUpperInvariant();
                sizes[s] = sizes.GetValueOrDefault(s) + (int)Math.Round(q.Value);
            }
            break;
        }
        if (read.Count == 0) return Stop("No sizes were found. The first row needs the headings Order_no, Size and Qty. Nothing was saved.");

        var existing = (await _db.PoSizes.ToListAsync()).ToDictionary(x => x.MiePo, StringComparer.OrdinalIgnoreCase);
        foreach (var (number, sizes) in read)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(sizes);
            if (existing.TryGetValue(number, out var had)) { if (had.Sizes != json) had.Sizes = json; }
            else _db.PoSizes.Add(new PoSize { MiePo = number, Sizes = json });
        }
        _audit.Record("LinePlan", lineId.ToString(), $"Size file uploaded: {read.Count} PO(s)", "Update");
        await _db.SaveChangesAsync();
        var here = f.Factory.SelectMany(l => l.Rows).Where(r => !r.Completed && !string.IsNullOrWhiteSpace(r.MiePo)).Select(r => r.MiePo!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        this.Success($"Sizes saved for {read.Count:N0} PO(s). {here.Count(read.ContainsKey):N0} of the {here.Count:N0} open {f.Line.Factory} PO(s) are in this file.");
        return Back(f.Line);
    }

    [HttpPost("Upload")]
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Upload(Guid lineId, IFormFile? file)
    {
        if (await FactoryAsync(lineId, tracked: true) is not { } f) return NotFound();
        IActionResult Stop(string message) { this.Fail(message); return Back(f.Line); }
        if (file == null || file.Length == 0 || !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return Stop("Choose the cutting schedule as an .xlsx file.");
        if (file.Length > 10_000_000) return Stop("The file is larger than 10 MB.");

        var temp = Path.GetTempFileName();
        List<XlsxGrid> sheets;
        try
        {
            await using (var stream = System.IO.File.Create(temp)) await file.CopyToAsync(stream);
            sheets = XlsxGrid.Read(temp);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
        {
            return Stop("The file could not be read as an Excel workbook. Nothing was saved.");
        }
        finally { System.IO.File.Delete(temp); }

        // the Materials sheet: marker plan date and the fabric and trim notes of each PO
        var materials = 0;
        var byPo = f.Factory.SelectMany(l => l.Rows).Where(r => !r.Completed && !string.IsNullOrWhiteSpace(r.MiePo)).ToLookup(r => r.MiePo!.Trim(), StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in sheets)
            for (var head = 1; head <= Math.Min(20, sheet.LastRow); head++)
            {
                int Col(string name) => Enumerable.Range(1, sheet.LastColumn).FirstOrDefault(c => string.Equals(sheet[head, c]?.ToString()?.Trim(), name, StringComparison.OrdinalIgnoreCase));
                int pc = Col("MIE PO"), mp = Col("Marker plan"), n1 = Col("Fabric note 1"), n2 = Col("Fabric note 2"), tn = Col("Sewing trim note");
                if (pc == 0 || n1 + n2 + tn + mp == 0) continue;
                for (var row = head + 1; row <= sheet.LastRow; row++)
                {
                    var number = sheet[row, pc] switch { double n => n.ToString("0", CultureInfo.InvariantCulture), var v => v?.ToString()?.Trim() };
                    if (string.IsNullOrEmpty(number)) continue;
                    foreach (var r in byPo[number])
                    {
                        if (mp > 0 && Date(sheet[row, mp]) is { } m) r.MarkerPlan = m;
                        if (n1 > 0 && sheet[row, n1]?.ToString()?.Trim() is { Length: > 0 } a) r.FabricNote1 = a.Length > 200 ? a[..200] : a;
                        if (n2 > 0 && sheet[row, n2]?.ToString()?.Trim() is { Length: > 0 } b) r.FabricNote2 = b.Length > 200 ? b[..200] : b;
                        if (tn > 0 && sheet[row, tn]?.ToString()?.Trim() is { Length: > 0 } t) r.TrimNote = t.Length > 200 ? t[..200] : t;
                        materials++;
                    }
                }
                break;
            }

        foreach (var sheet in sheets.OrderByDescending(s => s.Name.Equals("Schedule", StringComparison.OrdinalIgnoreCase)))
        {
            for (var head = 1; head <= Math.Min(20, sheet.LastRow); head++)
            {
                int Column(params string[] names) => Enumerable.Range(1, sheet.LastColumn)
                    .FirstOrDefault(c => names.Any(n => string.Equals(sheet[head, c]?.ToString()?.Trim(), n, StringComparison.OrdinalIgnoreCase)));
                var po = Column("MIE PO", "PO"); var feed = Column("Feed date", "Feed");
                if (po == 0 || feed == 0) continue;
                var revised = Column("Revised feed"); var qty = Column("Order pcs"); var input = Column("Input 11 Dec");
                // the tracker columns of the workbook: whatever the team typed in Excel is taken over
                var cutC = Column("Cut total", "Cut pcs"); var sentC = Column("Sent total", "Sent pcs"); var recC = Column("Received total", "Rcvd pcs", "Received pcs"); var fedC = Column("Fed total", "Fed pcs");
                var ownerC = Column("Owner"); var cdC = Column("Cut complete"); var sdC = Column("Dispatch date"); var rdC = Column("Receipt date"); var fabC = Column("Fabric ready", "Fabric"); var mkC = Column("Marker ready", "Marker"); var noteC = Column("Action / remark", "Owner and remarks"); var refC = Column("Transfer ref.");
                int? Pcs(object? v) => v switch { double n when n >= 0 => (int)Math.Round(n), string t when int.TryParse(t.Replace(",", ""), out var n) && n >= 0 => n, _ => null };
                bool? Yes(object? v) => v switch { bool b => b, double n => n != 0, string t when t.Trim().Length > 0 => t.Trim().ToLowerInvariant() is "ok" or "yes" or "y" or "true" or "ready" or "1", _ => null };
                int quantities = 0, notes = 0;

                var open = f.Factory.SelectMany(l => l.Rows).Where(r => !r.Completed && !string.IsNullOrWhiteSpace(r.MiePo))
                    .ToLookup(r => r.MiePo!.Trim(), StringComparer.OrdinalIgnoreCase);
                int set = 0, missing = 0, fedNotHere = 0;
                for (var row = head + 1; row <= sheet.LastRow; row++)
                {
                    var number = sheet[row, po] switch { double n => n.ToString("0", CultureInfo.InvariantCulture), var v => v?.ToString()?.Trim() };
                    var date = Date(revised > 0 ? sheet[row, revised] : null) ?? Date(sheet[row, feed]);
                    if (string.IsNullOrEmpty(number) || date == null) continue;
                    var found = open[number].ToList();
                    if (qty > 0 && sheet[row, qty] is double q && found.Any(r => r.Qty == (int)q)) found = found.Where(r => r.Qty == (int)q).ToList();
                    if (found.Count == 0) { missing++; continue; }
                    foreach (var r in found)
                    {
                        r.FeedDate = date;
                        if (cutC > 0 && Pcs(sheet[row, cutC]) is { } c) { r.CutQty = c; quantities++; }
                        if (sentC > 0 && Pcs(sheet[row, sentC]) is { } s) r.SentQty = s;
                        if (recC > 0 && Pcs(sheet[row, recC]) is { } rc) r.ReceivedQty = rc;
                        if (fedC > 0 && Pcs(sheet[row, fedC]) is { } fd && fd > r.InputQty) r.InputQty = fd;
                        if (ownerC > 0 && sheet[row, ownerC]?.ToString()?.Trim() is { Length: > 0 } ow) r.CutOwner = ow.Length > 100 ? ow[..100] : ow;
                        if (cdC > 0 && Date(sheet[row, cdC]) is { } cd) r.CutDoneDate = cd;
                        if (sdC > 0 && Date(sheet[row, sdC]) is { } sd) r.SentDate = sd;
                        if (rdC > 0 && Date(sheet[row, rdC]) is { } rd) r.ReceivedDate = rd;
                        if (fabC > 0 && Yes(sheet[row, fabC]) is { } fb) r.FabricReady = fb;
                        if (mkC > 0 && Yes(sheet[row, mkC]) is { } mk) r.MarkerReady = mk;
                        if (refC > 0 && sheet[row, refC]?.ToString()?.Trim() is { Length: > 0 } rf) r.TransferRef = rf.Length > 60 ? rf[..60] : rf;
                        if (noteC > 0 && sheet[row, noteC]?.ToString()?.Trim() is { Length: > 0 } nt) { r.CutRemark = nt.Length > 300 ? nt[..300] : nt; notes++; }
                    }
                    set += found.Count;
                    if (input > 0 && sheet[row, input] is double fed && found.Sum(r => r.InputQty) < fed) fedNotHere++;
                }
                if (set == 0) return Stop($"No PO of the file is on the {f.Line.Factory} plan. Nothing was saved.");
                _audit.Record("LinePlan", lineId.ToString(), $"Cutting schedule uploaded: {set} feed date(s)", "Update");
                await _db.SaveChangesAsync();
                this.Success($"Excel taken over for {set} order(s): feed dates" + (cutC + sentC + recC + fedC > 0 ? ", cut / sent / received / fed pieces" : "") + (fabC + mkC > 0 ? ", fabric and marker" : "") + (notes > 0 ? ", remarks" : "") + (materials > 0 ? $", materials of {materials} order(s)" : "") + "." + (missing > 0 ? $" {missing} PO(s) of the file are not on the plan." : "")
                    + (fedNotHere > 0 ? $" {fedNotHere} PO(s) show more pieces fed in the file than here: check Fed pcs." : ""));
                return Back(f.Line);
            }
        }
        return Stop("No sheet with the headings PO (or MIE PO) and Feed date was found. Nothing was saved.");
    }

    private static DateOnly? Date(object? value) => value switch
    {
        DateTime d => DateOnly.FromDateTime(d),
        double n when n > 40000 && n < 80000 => DateOnly.FromDateTime(DateTime.FromOADate(n)),
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => DateOnly.FromDateTime(d),
        _ => null,
    };

    // ---------------------------------------------------------------- one group of the cutting preparation plan ("Detail view")
    [HttpGet("DetailExcel")]
    public async Task<IActionResult> DetailExcel(Guid lineId, Guid[] rows)
    {
        if (await FactoryAsync(lineId) is not { } f) return NotFound();
        var calendar = await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == f.Line.Region).ToListAsync();
        var asked = rows.ToHashSet();
        var items = CutFlow.Items(f.Factory, calendar, Today).Where(i => asked.Contains(i.Row.Id))
            .OrderBy(i => (i.Row.Color ?? "").Trim().ToUpperInvariant()).ThenBy(i => i.Dates.Cut).ToList();
        if (items.Count == 0) return NotFound();

        var numbers = items.Where(i => !string.IsNullOrWhiteSpace(i.Row.MiePo)).Select(i => i.Row.MiePo!.Trim()).Distinct().ToList();
        var sizes = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in await _db.PoSizes.AsNoTracking().Where(s => numbers.Contains(s.MiePo)).ToListAsync()) sizes[s.MiePo] = s.Values();

        using var book = DetailWorkbook(items, sizes);
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        var head = items[0];
        var name = $"Cutting preparation {head.Row.Model} {head.Row.FabricQul} {head.Dates.Cut.ToString("MMM yyyy", CultureInfo.InvariantCulture)}";
        name = string.Join(" ", string.Concat(name.Select(ch => "\\/:*?\"<>|".Contains(ch) ? ' ' : ch)).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
    }

    /// <summary>The Detail view table as a sheet: same headings and order, a column per size, then the combined total.</summary>
    public static XLWorkbook DetailWorkbook(List<CutItem> items, IReadOnlyDictionary<string, Dictionary<string, int>> poSizes)
    {
        var sized = items.Select(i => (Item: i, Sizes: i.Row.MiePo != null && poSizes.TryGetValue(i.Row.MiePo.Trim(), out var s) ? s : null)).ToList();
        var cols = sized.Where(x => x.Sizes != null).SelectMany(x => x.Sizes!.Keys).Distinct().OrderBy(CutFlow.SizeOrder).ToList();
        var head = items[0];
        var colours = items.Select(i => (i.Row.Color ?? "").Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

        var book = new XLWorkbook();
        var ws = book.Worksheets.Add("Detail");
        ws.Cell(1, 1).Value = $"Model {head.Row.Model} · Fabric Qul {head.Row.FabricQul} · Color {string.Join(", ", colours)} · {head.Dates.Cut.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";
        ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 13;

        var heads = new List<string> { "Color", "MIE PO", "Line", "Cut", "ACT ETD", "Material status" };
        heads.AddRange(cols);
        heads.Add("Size total"); heads.Add("Qnty");
        for (var c = 0; c < heads.Count; c++) ws.Cell(3, c + 1).SetValue(heads[c]);

        var row = 4;
        foreach (var (i, s) in sized)
        {
            var r = i.Row;
            var fabric = string.Join(" · ", new[] { r.Fab, r.FabEta }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()));
            var values = new List<XLCellValue> { r.Color ?? "", r.MiePo ?? "", i.Line.Name, Day(i.Dates.Cut), PlanColumns.ActEtd(i.Line, r, i.Dates) is { } etd ? Day(etd) : Blank.Value, "Fabric: " + (fabric.Length == 0 ? "–" : fabric) };
            foreach (var size in cols) values.Add(s != null && s.TryGetValue(size, out var q) ? q : Blank.Value);
            values.Add(s != null ? s.Values.Sum() : "no sizes"); values.Add(r.Qty);
            for (var c = 0; c < values.Count; c++) ws.Cell(row, c + 1).Value = values[c];
            // sizes that do not add up to the Qnty are red, as on the screen
            if (s != null && s.Values.Sum() != r.Qty) ws.Cell(row, heads.Count - 1).Style.Font.FontColor = XLColor.FromHtml("#dc2626");
            row++;
        }

        ws.Cell(row, 1).Value = "Combined total";
        ws.Cell(row, 6).Value = $"{items.Count(i => i.Row.Fab?.Trim().StartsWith("ok", StringComparison.OrdinalIgnoreCase) == true)} of {items.Count} fabric ready";
        for (var c = 0; c < cols.Count; c++) ws.Cell(row, 7 + c).Value = sized.Sum(x => x.Sizes != null && x.Sizes.TryGetValue(cols[c], out var q) ? q : 0);
        ws.Cell(row, heads.Count - 1).Value = sized.Sum(x => x.Sizes?.Values.Sum() ?? 0);
        ws.Cell(row, heads.Count).Value = items.Sum(i => i.Row.Qty);
        var total = ws.Range(row, 1, row, heads.Count);
        total.Style.Font.Bold = true; total.Style.Fill.BackgroundColor = XLColor.FromHtml("#e6f4f1");

        var header = ws.Range(3, 1, 3, heads.Count);
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#115e59"); header.Style.Font.FontColor = XLColor.White; header.Style.Font.Bold = true;
        var table = ws.Range(3, 1, row, heads.Count);
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin; table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Columns(4, 5).Style.DateFormat.Format = "dd-MMM-yy";
        ws.SheetView.FreezeRows(3);
        ws.Columns().AdjustToContents(3, row, 8d, 45d);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.FitToPages(1, 0);
        return book;
    }

    // ---------------------------------------------------------------- the daily tracker and exception report
    [HttpGet("Excel")]
    public async Task<IActionResult> Excel(Guid lineId)
    {
        if (await FactoryAsync(lineId) is not { } f) return NotFound();
        var calendar = await _db.PlanHolidays.AsNoTracking().Where(h => h.Region == f.Line.Region).ToListAsync();
        var items = CutFlow.Items(f.Factory, calendar, Today).Where(i => i.FeedLeft > 0).ToList();

        using var book = new XLWorkbook();
        Sheet(book, "Tracker", items);
        var next = CutFlow.NextWorkDay(Today, calendar);
        var materialsSheet = book.Worksheets.Add("Materials");
        string[] mh = { "Line", "MIE PO", "Style", "Fabric", "Colour", "Marker plan", "Original cut", "Original feed", "Fabric note 1", "Fabric note 2", "Sewing trim note", "Plan cut pcs", "Plan input pcs" };
        for (var c = 0; c < mh.Length; c++) materialsSheet.Cell(1, c + 1).Value = mh[c];
        var mr = 2;
        foreach (var i in items)
        {
            var r = i.Row;
            XLCellValue[] mv = { i.Line.Name, r.MiePo ?? "", r.Model, r.FabricQul ?? "", r.Color ?? "", r.MarkerPlan is { } mp ? Day(mp) : Blank.Value, Day(i.Dates.Cut), Day(i.Dates.Input), r.FabricNote1 ?? "", r.FabricNote2 ?? "", r.TrimNote ?? "", r.Qty, r.Qty };
            for (var c = 0; c < mv.Length; c++) materialsSheet.Cell(mr, c + 1).Value = mv[c];
            mr++;
        }
        materialsSheet.Range(1, 1, 1, mh.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#1e293b");
        materialsSheet.Range(1, 1, 1, mh.Length).Style.Font.FontColor = XLColor.White; materialsSheet.Range(1, 1, 1, mh.Length).Style.Font.Bold = true;
        materialsSheet.Columns(6, 8).Style.DateFormat.Format = "dd-MMM-yy";
        materialsSheet.SheetView.FreezeRows(1); materialsSheet.Columns().AdjustToContents(8d, 40d);
        Sheet(book, "Exceptions", items.Where(i => CutFlow.Problems(i, Today, next).Count > 0).ToList(), i => string.Join("; ", CutFlow.Problems(i, Today, next)));
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{f.Line.Factory} cutting tracker {Today:yyyy-MM-dd}.xlsx");
    }

    private void Sheet(XLWorkbook book, string name, List<CutItem> items, Func<CutItem, string>? problem = null)
    {
        var ws = book.Worksheets.Add(name);
        string[] heads = { "Line", "PO", "Style", "Open pcs", "Plan cut", "Cut by", "Send by", "Receive by", "Feed", "Cut total", "Sent total", "Received total", "Fed total", "Cut complete", "Dispatch date", "Receipt date", "Fabric ready", "Marker ready", "Next action", "Transfer ref.", "Recovery date", "Owner and remarks", "Problem", "Owner", "Original feed", "Count check", "Cut delay days", "Dispatch delay days", "Receipt delay days", "Transfer factory", "Transfer line" };
        for (var c = 0; c < heads.Length; c++) ws.Cell(1, c + 1).Value = heads[c];
        var row = 2;
        foreach (var i in items)
        {
            var r = i.Row;
            XLCellValue[] values = { i.Line.Name, r.MiePo ?? "", r.Model, i.FeedLeft, Day(i.Dates.Cut), Day(i.CutBy), i.Transfer ? Day(i.SendBy) : Blank.Value, i.Transfer ? Day(i.ReceiveBy) : Blank.Value, Day(i.Feed),
                r.CutQty, r.SentQty, r.ReceivedQty, r.InputQty, r.CutDoneDate is { } cdd ? Day(cdd) : Blank.Value, r.SentDate is { } sdd ? Day(sdd) : Blank.Value, r.ReceivedDate is { } rdd ? Day(rdd) : Blank.Value, i.FabricOk ? "Yes" : "No", r.MarkerReady ? "Yes" : "No", i.NextAction(Today), r.TransferRef ?? "", r.RecoveryDate is { } rd ? Day(rd) : Blank.Value, r.CutRemark ?? "", problem?.Invoke(i) ?? "", r.CutOwner ?? "", Day(i.Dates.Input), i.WrongCount ? "Check" : "OK", i.CutDelayDays(Today), i.Transfer ? i.SendDelayDays(Today) : Blank.Value, i.Transfer ? i.ReceiveDelayDays(Today) : Blank.Value, r.TransferFactory ?? "", r.TransferLine ?? "" };
            for (var c = 0; c < values.Length; c++) ws.Cell(row, c + 1).Value = values[c];
            // late deadlines are red, as on the screen
            foreach (var (column, late) in new[] { (6, i.CutLate(Today)), (7, i.SendLate(Today)), (8, i.ReceiveLate(Today)), (9, i.FeedLate(Today)) })
                if (late) ws.Cell(row, column).Style.Fill.BackgroundColor = XLColor.FromHtml("#fecaca");
            row++;
        }
        var header = ws.Range(1, 1, 1, heads.Length);
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#1e293b"); header.Style.Font.FontColor = XLColor.White; header.Style.Font.Bold = true;
        ws.Columns(5, 9).Style.DateFormat.Format = "dd-MMM-yy";
        ws.Columns(14, 16).Style.DateFormat.Format = "dd-MMM-yy";
        ws.Column(21).Style.DateFormat.Format = "dd-MMM-yy";
        ws.Column(25).Style.DateFormat.Format = "dd-MMM-yy";
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(1, row - 1), heads.Length).SetAutoFilter();
        ws.Columns().AdjustToContents(8d, 40d);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.FitToPages(1, 0); ws.PageSetup.SetRowsToRepeatAtTop(1, 1);
    }

    private static XLCellValue Day(DateOnly d) => d == default ? Blank.Value : d.ToDateTime(TimeOnly.MinValue);
}
