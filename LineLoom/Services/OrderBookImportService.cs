using System.Globalization;
using System.Text.RegularExpressions;
using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

public record OrderBookSheetInfo(string Name, int HeaderRow, int DataRows, int MonthColumns, string Segment, bool Cancelled, bool Importable, string? Note);
public record OrderBookSheetChoice(string Name, string Segment, bool Cancelled);
public record OrderBookSheetResult(string Sheet, int Created, int Updated, int Skipped, List<string> Problems);

/// <summary>
/// Reads the old "All Orders" Excel workbooks (SL: 2026-BL, Repair Kits, Cancelled… / International: Myanmar-2026,
/// Rain wear, Winter, BD, Cancelled…). Columns are matched by header name (the layout differs from year to year), the
/// header row is found automatically, and rows are upserted on Region + MIE PO, so re-importing a newer copy of the
/// workbook updates the system instead of duplicating it.
/// </summary>
public class OrderBookImportService
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public OrderBookImportService(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    // header aliases, compared after Norm() (lower case, letters and digits only)
    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["rec"] = new[] { "recdate", "receviveddate", "receveddate", "receiveddate", "recevieddate", "recieveddate" },
        ["req"] = new[] { "reqdate", "requireddate" },
        ["std"] = new[] { "standardleadtime", "standedleadtime", "standerdleadtime" },
        ["contract"] = new[] { "contractno", "week" },
        ["po"] = new[] { "miepo", "orderno" },
        ["d365"] = new[] { "d365po" },
        ["model"] = new[] { "model" },
        ["quality"] = new[] { "quality" },
        ["colour"] = new[] { "colour", "color" },
        ["qty"] = new[] { "qty" },
        ["location"] = new[] { "location" },
        ["smv"] = new[] { "smv" },
        ["main"] = new[] { "maincategory" },
        ["cat"] = new[] { "category" },
        ["comments"] = new[] { "comments", "comment" },
        ["prod"] = new[] { "productioncomplete" },
        ["tobesew"] = new[] { "tobesew" },
        ["shipdate"] = new[] { "shipdate" },
        ["shipped"] = new[] { "shippedqty" },
        ["fob"] = new[] { "fob" },
        ["cm"] = new[] { "cm" },
        ["mqc"] = new[] { "mqc", "mcq" },
        ["catno"] = new[] { "catogerynumber", "catogerynuber", "categorynumber", "categoryno" },
    };

    private static string Norm(string? s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", "");

    private static readonly string[] MonthKeys = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

    /// <summary>"Nov\n2025", "Sep-26", "July 2026-", "2025 November Produced Pcs2", "Aus\n2025" (typo) → first of that month.</summary>
    public static DateOnly? ParseMonthHeader(object? cell)
    {
        if (cell is DateTime d) return new DateOnly(d.Year, d.Month, 1);
        if (cell is not string text) return null;
        var s = text.ToLowerInvariant().Replace("\n", " ").Trim();
        var mm = Regex.Match(s, "(jan|feb|mar|apr|may|jun|jul|aug|aus|sep|oct|nov|dec)[a-z]*");
        if (!mm.Success) return null;
        var key = mm.Groups[1].Value == "aus" ? "aug" : mm.Groups[1].Value;
        var month = Array.IndexOf(MonthKeys, key) + 1;
        int year;
        var y4 = Regex.Match(s, "(20\\d\\d)");
        if (y4.Success) year = int.Parse(y4.Groups[1].Value);
        else
        {
            var y2 = Regex.Match(s, "(?:^|[^0-9])(\\d\\d)(?:[^0-9]|$)");
            if (!y2.Success) return null;
            year = 2000 + int.Parse(y2.Groups[1].Value);
        }
        return new DateOnly(year, month, 1);
    }

    private sealed class Layout
    {
        public int HeaderRow;
        public Dictionary<string, int> Col = new();
        public List<(int Col, DateOnly Month)> Months = new();
        public bool Headerless;   // the SL "Cancelled Order list": Contract, PO, Model, Quality, Colour, Qty, -, Comments
        public bool HeaderlessBefore;   // …which has such short rows above a proper header row further down
        public int FirstRow => HeaderlessBefore ? 1 : HeaderRow + 1;
    }

    private static Layout? FindLayout(XlsxGrid ws, bool cancelled = false)
    {
        var lastCol = ws.LastColumn;
        for (var r = 1; r <= (cancelled ? Math.Min(ws.LastRow, 400) : 12); r++)
        {
            var names = new Dictionary<int, string>();
            for (var c = 1; c <= lastCol; c++) names[c] = Norm(ws[r, c] as string);
            if (!names.Values.Contains("qty") || !names.Values.Contains("model")) continue;
            var lay = new Layout { HeaderRow = r, HeaderlessBefore = cancelled && r > 1 };
            foreach (var (key, al) in Aliases)
            {
                var hit = names.Where(n => al.Contains(n.Value)).Select(n => n.Key).DefaultIfEmpty(0).First();   // first match wins (cancelled sheets repeat Model/Qty)
                if (hit > 0) lay.Col[key] = hit;
            }
            // monthly produced pieces sit between "Production complete" and "To be sew"
            if (lay.Col.TryGetValue("prod", out var p0) && lay.Col.TryGetValue("tobesew", out var p1))
                for (var c = p0 + 1; c < p1; c++)
                    if (ParseMonthHeader(ws[r, c]) is { } m) lay.Months.Add((c, m));
            return lay;
        }
        return null;
    }

    private static (string Segment, bool Cancelled) Guess(string sheet)
    {
        var s = sheet.ToLowerInvariant();
        var cancelled = s.Contains("cancel");
        var seg = s.Contains("repair") ? "Repair Kits" : s.Contains("rain") ? "Rainwear" : s.Contains("winter") ? "Winter"
            : Regex.IsMatch(s, @"(^|[^a-z])bd([^a-z]|$)") ? "BD" : "Main";
        return (seg, cancelled);
    }

    private static bool IsSummarySheet(string name) =>
        Regex.IsMatch(name, @"pivot|summary|presentation|forecast|specification|shipment|sipment|^sheet\d*$|^sum$|^table\d*|^sah|shipped", RegexOptions.IgnoreCase);

    public List<OrderBookSheetInfo> Scan(string path)
    {
        var list = new List<OrderBookSheetInfo>();
        foreach (var ws in XlsxGrid.Read(path))
        {
            var (seg, cancelled) = Guess(ws.Name);
            var lay = FindLayout(ws, cancelled);
            if (lay is null && cancelled) lay = new Layout { HeaderRow = 0, Headerless = true };
            if (lay is null) { list.Add(new(ws.Name, 0, 0, 0, seg, cancelled, false, "No order columns (MODEL + QTY) found")); continue; }
            var rows = 0;
            for (var r = lay.FirstRow; r <= ws.LastRow; r++) if (r != lay.HeaderRow && ReadRow(ws, r, lay) is not null) rows++;
            var note = IsSummarySheet(ws.Name) ? "Looks like a summary / pivot sheet" : null;
            list.Add(new(ws.Name, lay.HeaderRow, rows, lay.Months.Count, seg, cancelled, rows > 0, note));
        }
        return list;
    }

    private sealed record Row(string Po, DateOnly? Rec, DateOnly? Req, int? Std, string? Contract, string? D365, string Model, string? Quality, string? Colour,
        int Qty, string? Location, decimal Smv, string? Main, string? Cat, string? Comments, int? Produced, List<(DateOnly Month, int Qty)> Months,
        int? Shipped, DateOnly? ShipDate, decimal? Fob, decimal? Cm, string? Mqc, int? CatNo = null);

    private static string? Str(object? v) => v switch
    {
        null => null,
        double d when d == Math.Floor(d) && Math.Abs(d) < 1e15 => ((long)d).ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd"),
        _ => Regex.Replace(v.ToString()!.Trim(), @"\s+", " "),
    };

    private static double? Num(object? v) => v switch
    {
        double d => d,
        string s when double.TryParse(s.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    private static DateOnly? Date(object? v) => v switch
    {
        DateTime d => DateOnly.FromDateTime(d),
        double d when d > 20000 && d < 80000 => DateOnly.FromDateTime(DateTime.FromOADate(d)),
        string s when DateTime.TryParseExact(s, new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => DateOnly.FromDateTime(d),
        _ => null,
    };

    /// <summary>Null for blank lines, sub-totals and "Grand Total" rows (no MIE PO, model or quantity).</summary>
    private static Row? ReadRow(XlsxGrid ws, int r, Layout lay)
    {
        object? Get(string key) => lay.Col.TryGetValue(key, out var c) ? ws[r, c] : null;
        if (lay.Headerless || (lay.HeaderlessBefore && r < lay.HeaderRow))
        {
            var hpo = Str(ws[r, 2]); var hq = Num(ws[r, 6]); var hm = Str(ws[r, 3]);
            if (hpo is null || hq is null || hm is null || !Regex.IsMatch(hpo, @"^\d{5,}$")) return null;
            return new Row(hpo, null, null, null, Str(ws[r, 1]), null, hm, Str(ws[r, 4]), Str(ws[r, 5]),
                (int)Math.Round(hq.Value), null, 0, null, null, Str(ws[r, 8]), null, new(), null, null, null, null, null);
        }
        var po = Str(Get("po"));
        var qty = Num(Get("qty"));
        var model = Str(Get("model"));
        if (po is null || qty is null || model is null) return null;
        if (!Regex.IsMatch(po, @"^[A-Za-z0-9\-/]{3,40}$") || po.Contains("total", StringComparison.OrdinalIgnoreCase)) return null;

        var months = new List<(DateOnly, int)>();
        foreach (var (c, m) in lay.Months)
            if (Num(ws[r, c]) is { } q && Math.Round(q) != 0) months.Add((m, (int)Math.Round(q)));
        var smv = Num(Get("smv")) ?? 0;
        // summary / pivot blocks inside an order sheet hold small numbers that read as dates in 1950-1980: not an order line
        var recD = Date(Get("rec")); var reqD = Date(Get("req"));
        if ((recD is { Year: < 2015 }) || (reqD is { Year: < 2015 })) return null;
        return new Row(po, recD, reqD, Num(Get("std")) is { } s ? (int)s : null, Str(Get("contract")), Str(Get("d365")),
            model, Str(Get("quality")), Str(Get("colour")), (int)Math.Round(qty.Value), Str(Get("location")), Math.Round((decimal)smv, 4),
            Str(Get("main")), Str(Get("cat")), Str(Get("comments")), Num(Get("prod")) is { } p ? (int)Math.Round(p) : null, months,
            Num(Get("shipped")) is { } sh ? (int)Math.Round(sh) : null, Date(Get("shipdate")),
            Num(Get("fob")) is { } f ? Math.Round((decimal)f, 4) : null, Num(Get("cm")) is { } cm ? Math.Round((decimal)cm, 4) : null, Str(Get("mqc")),
            Num(Get("catno")) is { } cn && cn is > 0 and < 100000 ? (int)cn : null);
    }

    private Dictionary<string, string> _locFactory = new(StringComparer.OrdinalIgnoreCase);

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>Imports the chosen sheets in the order given; each sheet is saved on its own.</summary>
    public async Task<List<OrderBookSheetResult>> ImportAsync(string path, OrderBookRegion region, IReadOnlyList<OrderBookSheetChoice> sheets)
    {
        var wanted = sheets.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var grids = XlsxGrid.Read(path, wanted.Contains).ToDictionary(g => g.Name, StringComparer.Ordinal);
        var existing = await _db.OrderBook.Include(e => e.Months).Where(e => e.Region == region).ToDictionaryAsync(e => e.MiePo, StringComparer.OrdinalIgnoreCase);
        // factory of each location from the Location master ("CON 3" → CON otherwise)
        _locFactory = (await _db.OrderBookMasters.Where(m => m.Kind == ObMasterKind.Location && m.Factory != null)
            .Select(m => new { m.Name, m.Factory }).ToListAsync()).GroupBy(m => m.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Factory!, StringComparer.OrdinalIgnoreCase);
        var results = new List<OrderBookSheetResult>();
        var prevDetect = _db.ChangeTracker.AutoDetectChangesEnabled;
        _db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            foreach (var choice in sheets)
            {
                if (!grids.TryGetValue(choice.Name, out var ws)) { results.Add(new(choice.Name, 0, 0, 0, new() { "Sheet not found" })); continue; }
                var lay = FindLayout(ws, choice.Cancelled) ?? (choice.Cancelled ? new Layout { Headerless = true } : null);
                if (lay is null) { results.Add(new(choice.Name, 0, 0, 0, new() { "No order columns (MODEL + QTY) found" })); continue; }
                int created = 0, updated = 0, skipped = 0; var problems = new List<string>();
                for (var r = lay.FirstRow; r <= ws.LastRow; r++)
                {
                    if (r == lay.HeaderRow) continue;
                    Row? row;
                    try { row = ReadRow(ws, r, lay); }
                    catch (Exception ex) { problems.Add($"Row {r}: {ex.Message}"); skipped++; continue; }
                    if (row is null) { skipped++; continue; }

                    var isNew = !existing.TryGetValue(row.Po, out var e);
                    if (isNew)
                    {
                        e = new OrderBookEntry { Region = region, MiePo = row.Po, StandardLeadDays = OrderBookRules.DefaultLeadDays(region) };
                        _db.OrderBook.Add(e); existing[row.Po] = e; created++;
                    }
                    else updated++;
                    Apply(e!, row, choice, ws.Name, lay);
                }
                _db.ChangeTracker.DetectChanges();
                _audit.Record("OrderBook", null, $"Imported sheet '{ws.Name}' into the {OrderBookRules.Title(region)}: {created} added, {updated} updated", "Import");
                await _db.SaveChangesAsync();
                results.Add(new(ws.Name, created, updated, skipped, problems));
            }
        }
        finally { _db.ChangeTracker.AutoDetectChangesEnabled = prevDetect; }
        return results;
    }

    private void Apply(OrderBookEntry e, Row row, OrderBookSheetChoice choice, string sheet, Layout lay)
    {
        e.Segment = choice.Segment;
        e.SourceSheet = Cut(sheet, 100);
        // a cancelled-list sheet only carries a few columns: keep what the order sheet already gave us
        e.ReceivedDate = row.Rec ?? e.ReceivedDate;
        e.RequiredDate = row.Req ?? e.RequiredDate;
        if (row.Std is > 0 and < 1000) e.StandardLeadDays = row.Std.Value;
        e.ContractNo = Cut(row.Contract, 60) ?? e.ContractNo;
        e.D365Po = Cut(row.D365, 40) ?? e.D365Po;
        e.Model = Cut(row.Model, 60)!;
        e.Quality = Cut(row.Quality, 60) ?? e.Quality;
        e.Colour = Cut(row.Colour, 60) ?? e.Colour;
        e.Qty = row.Qty;
        if (row.Location != null) { e.Location = Cut(row.Location, 60); e.Factory = Cut(_locFactory.GetValueOrDefault(row.Location.Trim()) ?? OrderBookRules.FactoryOf(row.Location), 60); }
        if (row.Smv > 0) e.Smv = row.Smv;
        e.MainCategory = Cut(row.Main, 80) ?? e.MainCategory;
        e.Category = Cut(row.Cat, 80) ?? e.Category;
        e.Comments = Cut(row.Comments, 500) ?? e.Comments;
        if (row.Shipped != null) e.ShippedQty = Math.Max(0, row.Shipped.Value);
        e.ShipDate = row.ShipDate ?? e.ShipDate;
        e.Fob = row.Fob ?? e.Fob;
        e.Cm = row.Cm ?? e.Cm;
        e.Mqc = Cut(row.Mqc, 60) ?? e.Mqc;
        e.CategoryNumber = row.CatNo ?? e.CategoryNumber;
        if (choice.Cancelled) { e.Cancelled = true; e.CancelledOn ??= CancelDate(row.Comments); }

        // production: the sheet's month columns replace the stored months; any part of "Production complete"
        // that the month columns do not explain is kept as opening (pre-tracking) production
        if (lay.Months.Count > 0 || row.Produced != null)
        {
            var monthQty = row.Months.GroupBy(m => m.Month).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
            foreach (var old in e.Months.Where(m => !monthQty.ContainsKey(m.Month)).ToList()) { e.Months.Remove(old); _db.OrderBookMonths.Remove(old); }
            foreach (var (m, q) in monthQty)
            {
                var cur = e.Months.FirstOrDefault(x => x.Month == m);
                if (cur is null) { cur = new OrderBookMonth { EntryId = e.Id, Entry = e, Month = m, Qty = q }; e.Months.Add(cur); _db.OrderBookMonths.Add(cur); }
                else cur.Qty = q;
            }
            var sum = monthQty.Values.Sum();
            e.OpeningProduced = Math.Max(0, (row.Produced ?? sum) - sum);
            e.RecalcProduced();
        }
    }

    private static DateOnly? CancelDate(string? comment)
    {
        if (comment is null) return null;
        var m = Regex.Match(comment, @"(\d{1,2})/(\d{1,2})/(\d{4})");
        return m.Success && DateOnly.TryParseExact(m.Value, new[] { "d/M/yyyy", "dd/MM/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }
}
