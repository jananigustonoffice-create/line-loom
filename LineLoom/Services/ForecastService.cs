using System.Globalization;
using System.Text.RegularExpressions;
using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

public record ForecastSheetInfo(string Name, bool Importable, string Kind, int HeaderRow, int Lines, DateOnly? FirstMonth, DateOnly Snapshot, long Pcs, string? Note, int Months = 12, bool Annual = false);
public record ForecastSheetChoice(string Name, DateOnly Snapshot, int? Year = null);
public record ForecastImportResult(string Sheet, DateOnly Snapshot, int Lines, long Pcs, bool Replaced);

public record ModelFacts(decimal? Smv, int? Category);

public class FcMonthRow
{
    public DateOnly Month { get; set; }
    public decimal? Budget { get; set; }
    public long FcPcs { get; set; }
    public decimal FcMin { get; set; }
    public DateOnly? FcSnapshot { get; set; }
    public long RecPcs { get; set; }
    public decimal RecMin { get; set; }
    public decimal BookedMin { get; set; }
    public decimal ProdMin { get; set; }
    public bool Past { get; set; }
    public bool Current { get; set; }
}

public class FcCategoryRow
{
    public int Category { get; set; }
    public string Name { get; set; } = "";
    public long Pcs { get; set; }
    public decimal Min { get; set; }
    public decimal AvgSmv => Pcs > 0 ? Min / Pcs : 0;
    public decimal Demand { get; set; }
    public decimal? Output { get; set; }
    public decimal? LinesNeeded => Output is > 0 ? Demand / Output : null;
    public string? Lines { get; set; }
    public string? Backup { get; set; }
    public string? BasedModel { get; set; }
    public string? TopModel { get; set; }
    public string? Note { get; set; }
    public decimal Recent { get; set; }
    public decimal[] MonthMin { get; set; } = new decimal[ForecastUpload.MaxMonths];
}

public class FcModelRow
{
    public ForecastLine Line { get; set; } = null!;
    public decimal Smv { get; set; }
    public int Category { get; set; }
    public decimal Min => Line.Pcs * Smv;
}

/// <summary>
/// The planners' "Forecast vs Actual" workbook, inside the system. The buyer forecast (pcs per ETD month) is stored per dated upload;
/// minutes come from the system's own SMV (Order Book Master, then the latest order of the model, then the figure in the buyer file);
/// the actuals — received, booked for delivery and produced — are read from the order book, so nothing is typed twice.
/// </summary>
public class ForecastService
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public ForecastService(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    // ------------------------------------------------------------------ helpers
    private static string Norm(string? s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9*]", "");
    private static string? Text(object? v) => v switch
    {
        null => null,
        double d when d == Math.Floor(d) && Math.Abs(d) < 1e15 => ((long)d).ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd"),
        _ => v.ToString()!.Trim() is { Length: > 0 } t ? t : null,
    };
    private static double? Num(object? v) => v switch
    {
        double d => d,
        string s when double.TryParse(s.Replace(",", "").Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };
    private static DateOnly? SerialMonth(object? v) => v switch
    {
        DateTime d => new DateOnly(d.Year, d.Month, 1),
        double d when d > 40000 && d < 60000 => new DateOnly(DateTime.FromOADate(d).Year, DateTime.FromOADate(d).Month, 1),
        _ => null,
    };
    public static DateOnly Month1(DateOnly d) => new(d.Year, d.Month, 1);

    /// <summary>"Supplier FC 260701", "FC PCS 250905", "PCS FC 2026-04-01" … → the date in the sheet name.</summary>
    public static DateOnly? DateFromName(string name)
    {
        var m = Regex.Match(name, @"(?<!\d)(20\d{2})[-_. ]?(\d{2})[-_. ]?(\d{2})(?!\d)");
        if (m.Success && TryDate(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) is { } a) return a;
        m = Regex.Match(name, @"(?<!\d)(\d{2})[-_. ]?(\d{2})[-_. ]?(\d{2})(?!\d)");
        if (m.Success && TryDate(2000 + int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) is { } b) return b;
        return null;
    }
    private static DateOnly? TryDate(int y, int mo, int d) => mo is >= 1 and <= 12 && d is >= 1 and <= 31 && y is >= 2015 and <= 2060 && d <= DateTime.DaysInMonth(y, mo) ? new DateOnly(y, mo, d) : null;

    // ------------------------------------------------------------------ read the buyer workbook
    private sealed record Parsed(int HeaderRow, DateOnly FirstMonth, List<ForecastLine> Lines, int Count, bool Annual = false);

    /// <summary>Capacity months in a yearly forecast: April counts as half, the other eleven as one.</summary>
    private const decimal AnnualMonths = 11.5m;

    /// <summary>
    /// A yearly total spread over April – March: every month gets total / 11.5, April half of that.
    /// Rounded on the running total, so the twelve months always add up to the yearly figure.
    /// </summary>
    public static int[] SplitYear(decimal total, DateOnly first)
    {
        var months = new int[ForecastUpload.MaxMonths];
        decimal weight = 0, done = 0;
        for (var i = 0; i < 12; i++)
        {
            weight += first.AddMonths(i).Month == 4 ? 0.5m : 1m;
            var upTo = Math.Round(total * weight / AnnualMonths, 0, MidpointRounding.AwayFromZero);
            months[i] = (int)(upTo - done);
            done = upTo;
        }
        return months;
    }

    /// <summary>The yearly layout: one row per model / quality / colour with "PCS 12 month with buffer" instead of monthly quantities to use.</summary>
    private static Parsed? ParseAnnual(XlsxGrid g, int? year)
    {
        for (var hr = 1; hr <= Math.Min(g.LastRow, 15); hr++)
        {
            var heads = new Dictionary<string, int>();
            DateOnly? sheetMonth = null;
            for (var k = 1; k <= g.LastColumn; k++)
            {
                if (SerialMonth(g[hr, k]) is { } mo) { sheetMonth ??= mo; continue; }
                var n = Norm(g[hr, k] as string); if (n.Length > 0 && !heads.ContainsKey(n)) heads[n] = k;
            }
            if (!heads.TryGetValue("pcs12monthwithbuffer", out var cTotal)) continue;
            if (!heads.TryGetValue("m", out var cM) && !heads.TryGetValue("model", out cM)) continue;
            int cMqc = heads.GetValueOrDefault("mqc"), cSwm = heads.GetValueOrDefault("swm"), cType = heads.GetValueOrDefault("type");
            var first = new DateOnly(year ?? sheetMonth?.Year ?? DateTime.Today.Year + 1, 4, 1);
            var lines = new List<ForecastLine>();
            for (var r = hr + 1; r <= g.LastRow; r++)
            {
                var total = (decimal)(Num(g[r, cTotal]) ?? 0);
                if (total <= 0) continue;
                var model = Text(g[r, cM]);
                var mqc = cMqc > 0 ? Text(g[r, cMqc]) : null;
                string? q = null, c = null;
                if (model is null or "0")
                {
                    // new styles have no model number yet: MQC says what they are (NEWS), Type tells them apart
                    if (mqc is null) continue;
                    model = mqc; q = cType > 0 ? Text(g[r, cType]) : null;
                }
                else if (mqc != null && mqc.StartsWith(model) && mqc.Length > model.Length + 4) { q = mqc[model.Length..^4]; c = mqc[^4..]; }
                var smv = cSwm > 0 ? Num(g[r, cSwm]) : null;
                var line = new ForecastLine { Model = model, Quality = q, Colour = c, FileSmv = smv is > 0 ? (decimal)Math.Round(smv.Value, 2) : null };
                line.SetMonths(SplitYear(total, first));
                if (line.Pcs > 0) lines.Add(line);
            }
            if (lines.Count > 0) return new Parsed(hr, first, lines, 12, true);
        }
        return null;
    }

    private static Parsed? Parse(XlsxGrid g, int? year = null)
    {
        if (ParseAnnual(g, year) is { } annual) return annual;
        for (var hr = 1; hr <= Math.Min(g.LastRow, 8); hr++)
        {
            var heads = new Dictionary<string, int>();
            var dates = new List<(int Col, DateOnly Month)>();
            for (var k = 1; k <= g.LastColumn; k++)
            {
                var v = g[hr, k];
                if (SerialMonth(v) is { } mo) { dates.Add((k, mo)); continue; }
                var n = Norm(v as string); if (n.Length > 0 && !heads.ContainsKey(n)) heads[n] = k;
            }
            if (dates.Count < 6) continue;
            // some workbooks split the heading over two rows (CAT / Total above, MQC / qul col below)
            foreach (var r2 in new[] { hr + 1, hr - 1 })
                if (r2 >= 1 && r2 <= g.LastRow)
                    for (var k = 1; k <= g.LastColumn; k++) { var n = Norm(g[r2, k] as string); if (n.Length > 0 && !heads.ContainsKey(n) && SerialMonth(g[r2, k]) is null) heads[n] = k; }
            var modelIsMqc = false;
            if (!heads.TryGetValue("m", out var cM) && !heads.TryGetValue("model", out cM)) { if (!heads.TryGetValue("mqc", out cM)) continue; modelIsMqc = true; }
            // the first run of consecutive monthly columns (a second block, such as USA/CA, is ignored)
            var run = new List<(int Col, DateOnly Month)> { dates[0] };
            foreach (var d in dates.Skip(1)) { if (d.Col == run[^1].Col + 1 && d.Month == run[^1].Month.AddMonths(1)) run.Add(d); else if (run.Count >= 6) break; else run = new() { d }; }
            if (run.Count < 6) continue;
            run = run.Take(ForecastUpload.MaxMonths).ToList();
            int C(params string[] n) => n.Select(x => heads.GetValueOrDefault(x)).FirstOrDefault(i => i > 0);
            int cCat = C("cat"), cSwm = C("swm"), cQ = C("q"), cC = C("c"), cQc = C("qc", "qulcol"), cMqc = modelIsMqc ? 0 : C("mqc");
            var lines = new List<ForecastLine>();
            for (var r = hr + 1; r <= g.LastRow; r++)
            {
                var model = Text(g[r, cM]);
                if (model is null || !Regex.IsMatch(model, @"^[A-Za-z0-9\-]{2,14}$") || !model.Any(char.IsDigit) || (modelIsMqc && model.Length > 8)) continue;      // blank rows, "News+usa news" sub-totals
                var months = new int[ForecastUpload.MaxMonths];
                for (var i = 0; i < run.Count; i++) months[i] = (int)Math.Round(Num(g[r, run[i].Col]) ?? 0);
                if (months.Sum() <= 0) continue;
                string? q = cQ > 0 ? Text(g[r, cQ]) : null, c = cC > 0 ? Text(g[r, cC]) : null;
                var qc = cQc > 0 ? Text(g[r, cQc]) : null;
                if (q is null && c is null && qc != null && qc.Length > 4) { q = qc[..^4]; c = qc[^4..]; }
                if (q is null && c is null && cMqc > 0 && Text(g[r, cMqc]) is { } mqc && mqc.StartsWith(model) && mqc.Length > model.Length + 4) { q = mqc[model.Length..^4]; c = mqc[^4..]; }
                var smv = cSwm > 0 ? Num(g[r, cSwm]) : null;
                var cat = cCat > 0 ? Num(g[r, cCat]) : null;
                var line = new ForecastLine
                {
                    Model = model, Quality = q, Colour = c,
                    FileSmv = smv is > 0 ? (decimal)Math.Round(smv.Value, 2) : null,
                    FileCategory = cat is > 0 and < 1000 && cat == Math.Floor(cat.Value) ? (int)cat : null,
                };
                line.SetMonths(months);
                lines.Add(line);
            }
            // a grand-total row (its months equal the sum of all the others) is not a model
            var all = lines.Sum(l => (long)l.Pcs);
            lines.RemoveAll(l => lines.Count > 3 && l.Pcs * 2L >= all * 0.98 && l.Pcs * 2L <= all * 1.02);
            if (lines.Count > 0) return new Parsed(hr, run[0].Month, lines, run.Count);
        }
        return null;
    }

    private static bool Wanted(string name) => Regex.IsMatch(name, @"fc|forecast|pcs|etd", RegexOptions.IgnoreCase);

    public List<ForecastSheetInfo> Scan(string path, string fileName)
    {
        var list = new List<ForecastSheetInfo>();
        var fileDate = DateFromName(Path.GetFileNameWithoutExtension(fileName));
        foreach (var g in XlsxGrid.Read(path, Wanted))
        {
            var name = g.Name;
            var minutes = Regex.IsMatch(name, @"swm|min", RegexOptions.IgnoreCase);
            for (var r = 1; r <= Math.Min(3, g.LastRow) && !minutes; r++)
                for (var k = 1; k <= Math.Min(g.LastColumn, 12); k++) if (g[r, k] is string t && Regex.IsMatch(t, @"swm|sewing\s*min", RegexOptions.IgnoreCase) && !Regex.IsMatch(t, @"\*")) { minutes = true; break; }
            var p = minutes ? null : Parse(g);
            if (p != null && p.Lines.Count > 0 && p.Lines.Sum(l => (long)l.Pcs) / p.Lines.Count > 15000) { p = null; minutes = true; }
            var snap = DateFromName(name) ?? fileDate ?? (p is { Annual: true } ? DateOnly.FromDateTime(DateTime.Today) : p != null ? p.FirstMonth.AddMonths(-4) : DateOnly.FromDateTime(DateTime.Today));
            if (minutes) list.Add(new(name, false, "Sewing minutes", 0, 0, null, snap, 0, "Minutes sheet - the system works out minutes from pcs × SMV"));
            else if (p is null) list.Add(new(name, false, "Not a forecast", 0, 0, null, snap, 0, "No model + monthly ETD columns found"));
            else list.Add(new(name, true, p.Annual ? "Yearly pcs" : "Pcs by ETD month", p.HeaderRow, p.Lines.Count, p.FirstMonth, snap, p.Lines.Sum(l => (long)l.Pcs),
                p.Annual ? "Yearly \"PCS 12 month with buffer\" ÷ 11.5 per month, April half" : null, p.Count, p.Annual));
        }
        return list.OrderByDescending(s => s.Importable).ThenByDescending(s => s.Snapshot).ToList();
    }

    public async Task<List<ForecastImportResult>> ImportAsync(OrderBookRegion region, string path, string fileName, IList<ForecastSheetChoice> choices)
    {
        var names = choices.Select(c => c.Name).ToHashSet();
        var grids = XlsxGrid.Read(path, n => names.Contains(n));
        var results = new List<ForecastImportResult>();
        foreach (var ch in choices.OrderBy(c => c.Snapshot))
        {
            var g = grids.FirstOrDefault(x => x.Name == ch.Name);
            var p = g is null ? null : Parse(g, ch.Year);
            if (p is null) continue;
            var old = await _db.ForecastUploads.Where(u => u.Region == region && u.SnapshotDate == ch.Snapshot).ToListAsync();
            if (old.Count > 0) _db.ForecastUploads.RemoveRange(old);
            var up = new ForecastUpload
            {
                Region = region, Name = $"Buyer forecast {ch.Snapshot:yyyy-MM-dd}", SnapshotDate = ch.Snapshot, FirstMonth = p.FirstMonth, MonthCount = p.Count,
                SourceFile = fileName.Length > 200 ? fileName[..200] : fileName, SourceSheet = ch.Name.Trim(), LineCount = p.Lines.Count, TotalPcs = p.Lines.Sum(l => (long)l.Pcs),
            };
            foreach (var l in p.Lines) { l.Upload = up; up.Lines.Add(l); }
            _db.ForecastUploads.Add(up);
            results.Add(new(ch.Name.Trim(), ch.Snapshot, p.Lines.Count, up.TotalPcs, old.Count > 0));
            _audit.Record("Forecast", up.Id.ToString(), $"Buyer forecast {ch.Snapshot:dd-MMM-yyyy} loaded ({OrderBookRules.Slug(region)}): {p.Lines.Count} lines, {up.TotalPcs:N0} pcs", "Import");
            await _db.SaveChangesAsync();
        }
        return results;
    }

    // ------------------------------------------------------------------ what the system knows about a model
    public async Task<Dictionary<string, ModelFacts>> FactsAsync(OrderBookRegion region)
    {
        var facts = new Dictionary<string, ModelFacts>(StringComparer.OrdinalIgnoreCase);
        var latest = await _db.OrderBook.AsNoTracking().Where(e => e.Region == region && e.Smv > 0).OrderByDescending(e => e.RequiredDate)
            .Select(e => new { e.Model, e.Smv, e.CategoryNumber }).Take(8000).ToListAsync();
        foreach (var e in latest) facts.TryAdd(e.Model, new ModelFacts(e.Smv, e.CategoryNumber));
        foreach (var m in await _db.OrderBookMasters.AsNoTracking().Where(m => m.Kind == ObMasterKind.Model && m.Active).ToListAsync())
        {
            var smv = region == OrderBookRegion.SL ? m.Smv ?? m.SmvIntl : m.SmvIntl ?? m.Smv;
            facts.TryGetValue(m.Name, out var old);
            facts[m.Name] = new ModelFacts(smv ?? old?.Smv, m.CategoryNumber ?? old?.Category);
        }
        return facts;
    }

    private static (decimal Smv, int Cat) Effective(ForecastLine l, Dictionary<string, ModelFacts> facts)
    {
        facts.TryGetValue(l.Model, out var f);
        return (f?.Smv ?? l.FileSmv ?? 0, f?.Category ?? l.FileCategory ?? 0);
    }

    public async Task<decimal> WorkMonthsAsync(OrderBookRegion region)
        => (await _db.ForecastSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Region == region))?.WorkMonths ?? 11.5m;

    public async Task<Dictionary<int, string>> CategoryNamesAsync()
        => (await _db.OrderBookMasters.AsNoTracking().Where(m => m.Kind == ObMasterKind.Category && m.CategoryNumber != null).ToListAsync())
            .GroupBy(m => m.CategoryNumber!.Value).ToDictionary(g => g.Key, g => g.First().Name);

    // ------------------------------------------------------------------ Forecast vs Actual by month
    public async Task<List<FcMonthRow>> MonthsAsync(OrderBookRegion region, int year, Guid? versionId)
    {
        var from = new DateOnly(year, 1, 1); var to = new DateOnly(year, 12, 31);
        var rows = Enumerable.Range(1, 12).Select(m => new FcMonthRow { Month = new DateOnly(year, m, 1) }).ToList();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var r in rows) { r.Past = r.Month < Month1(today); r.Current = r.Month == Month1(today); }

        foreach (var b in await _db.ForecastBudgets.AsNoTracking().Where(b => b.Region == region && b.Month >= from && b.Month <= to).ToListAsync())
            rows.First(r => r.Month == b.Month).Budget = b.Minutes;

        // forecast: the chosen upload, or for each month the most recent upload that covers it
        var ups = await _db.ForecastUploads.AsNoTracking().Where(u => u.Region == region).OrderBy(u => u.SnapshotDate).ToListAsync();
        if (versionId != null) ups = ups.Where(u => u.Id == versionId).ToList();
        if (ups.Count > 0)
        {
            var facts = await FactsAsync(region);
            var ids = ups.Select(u => u.Id).ToList();
            var lines = await _db.ForecastLines.AsNoTracking().Where(l => ids.Contains(l.UploadId)).ToListAsync();
            var byUp = lines.GroupBy(l => l.UploadId).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var r in rows)
            {
                var up = ups.Where(u => u.FirstMonth <= r.Month && r.Month <= u.LastMonth).OrderByDescending(u => u.SnapshotDate).FirstOrDefault();
                if (up is null || !byUp.TryGetValue(up.Id, out var ls)) continue;
                var idx = (r.Month.Year - up.FirstMonth.Year) * 12 + r.Month.Month - up.FirstMonth.Month;
                foreach (var l in ls) { var q = l.Months[idx]; r.FcPcs += q; r.FcMin += q * Effective(l, facts).Smv; }
                r.FcSnapshot = up.SnapshotDate;
            }
        }

        // actuals from the order book
        var orders = await _db.OrderBook.AsNoTracking().Where(e => e.Region == region && !e.Cancelled)
            .Select(e => new { e.ReceivedDate, e.RequiredDate, e.Qty, e.Smv }).ToListAsync();
        foreach (var o in orders)
        {
            if (o.ReceivedDate is { } rd && rd >= from && rd <= to) { var r = rows[rd.Month - 1]; r.RecPcs += o.Qty; r.RecMin += o.Qty * o.Smv; }
            if (o.RequiredDate is { } qd && qd >= from && qd <= to) rows[qd.Month - 1].BookedMin += o.Qty * o.Smv;
        }
        var prod = await _db.OrderBookMonths.AsNoTracking().Where(m => m.Entry!.Region == region && m.Month >= from && m.Month <= to)
            .Select(m => new { m.Month, m.Qty, Smv = m.Entry!.Smv }).ToListAsync();
        foreach (var p in prod) rows[p.Month.Month - 1].ProdMin += p.Qty * p.Smv;
        return rows;
    }

    public async Task<List<int>> YearsAsync(OrderBookRegion region)
    {
        var ys = new HashSet<int> { DateTime.Today.Year };
        foreach (var u in await _db.ForecastUploads.AsNoTracking().Where(u => u.Region == region).Select(u => new { u.FirstMonth, u.MonthCount }).ToListAsync()) { ys.Add(u.FirstMonth.Year); ys.Add(u.FirstMonth.AddMonths(Math.Max(1, u.MonthCount) - 1).Year); }
        return ys.OrderBy(y => y).ToList();
    }

    // ------------------------------------------------------------------ category demand and lines needed
    public async Task<(List<FcCategoryRow> Rows, List<FcModelRow> Models, int Unknown)> CategoriesAsync(OrderBookRegion region, ForecastUpload up)
    {
        var facts = await FactsAsync(region);
        var names = await CategoryNamesAsync();
        var work = await WorkMonthsAsync(region);
        var plans = await _db.ForecastCategoryPlans.AsNoTracking().Where(p => p.Region == region).ToListAsync();
        var lines = await _db.ForecastLines.AsNoTracking().Where(l => l.UploadId == up.Id).ToListAsync();
        var models = lines.Select(l => { var (s, c) = Effective(l, facts); return new FcModelRow { Line = l, Smv = s, Category = c }; }).ToList();

        // recent output per category: minutes produced in the last 3 full months of the order book
        var end = Month1(DateOnly.FromDateTime(DateTime.Today)); var start = end.AddMonths(-3);
        var prod = await _db.OrderBookMonths.AsNoTracking().Where(m => m.Entry!.Region == region && m.Month >= start && m.Month < end)
            .Select(m => new { m.Qty, Smv = m.Entry!.Smv, Cat = m.Entry.CategoryNumber }).ToListAsync();
        var recent = prod.GroupBy(p => p.Cat ?? 0).ToDictionary(g => g.Key, g => g.Sum(p => p.Qty * p.Smv) / 3m);

        var rows = new List<FcCategoryRow>();
        foreach (var g in models.GroupBy(m => m.Category).OrderBy(g => g.Key == 0 ? int.MaxValue : g.Key))
        {
            var plan = plans.FirstOrDefault(p => p.CategoryNumber == g.Key);
            var row = new FcCategoryRow
            {
                Category = g.Key, Name = g.Key == 0 ? "No category yet" : names.GetValueOrDefault(g.Key, ""),
                Pcs = g.Sum(m => (long)m.Line.Pcs), Min = g.Sum(m => m.Min),
                Output = plan?.OutputPerLine, Lines = plan?.Lines, Backup = plan?.BackupLine, BasedModel = plan?.BasedModel, Note = plan?.Note,
                TopModel = g.GroupBy(m => m.Line.Model).OrderByDescending(x => x.Sum(m => m.Min)).First().Key,
                Recent = recent.GetValueOrDefault(g.Key),
            };
            row.Demand = work > 0 ? row.Min / work : 0;
            foreach (var m in g) for (var i = 0; i < ForecastUpload.MaxMonths; i++) row.MonthMin[i] += m.Line.Months[i] * m.Smv;
            rows.Add(row);
        }
        return (rows, models, models.Count(m => m.Smv == 0));
    }

    public async Task<List<FcModelRow>> ModelsAsync(OrderBookRegion region, ForecastUpload up)
    {
        var facts = await FactsAsync(region);
        var lines = await _db.ForecastLines.AsNoTracking().Where(l => l.UploadId == up.Id).ToListAsync();
        return lines.Select(l => { var (s, c) = Effective(l, facts); return new FcModelRow { Line = l, Smv = s, Category = c }; }).OrderByDescending(m => m.Min).ToList();
    }
}
