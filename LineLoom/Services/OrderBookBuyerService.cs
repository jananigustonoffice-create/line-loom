using System.Globalization;
using System.Text.RegularExpressions;
using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

/// <summary>One order of the buyer's file ("per order" sheet), plus its size split from the "per SKU" sheet.</summary>
public record BuyerOrder(string Po, DateOnly? Registered, DateOnly? Etd, string Model, string Quality, string Colour, int Qty, string? Mqc,
    string? Place, string? Comment, List<(string Size, int Qty)> Sizes)
{
    public int SizeTotal => Sizes.Sum(s => s.Qty);
}

public enum BuyerState { New, Changed, Matched, Cancelled }
public record BuyerChange(string Field, string? Old, string? New);

/// <summary>A buyer order matched against the order book.</summary>
public class BuyerRow
{
    public BuyerOrder Order { get; init; } = null!;
    public BuyerState State { get; set; }
    public Guid? EntryId { get; set; }
    public string? BookStatus { get; set; }
    public List<BuyerChange> Changes { get; } = new();
    public List<string> Warnings { get; } = new();
    public decimal? Smv { get; set; }
    public string? Category { get; set; }
}

public class BuyerFile
{
    public string FileName { get; set; } = "";
    public List<BuyerOrder> Orders { get; set; } = new();
    public long HeaderQty { get; set; }
    public List<string> Notes { get; } = new();
}

public record BuyerApproveResult(int Added, int Updated, int Skipped);

/// <summary>
/// Reads the buyer's ETD file ("YYYYMMDD_ETD_production_orders.xlsx": sheet "per order" with req date / production place / PO # / Model /
/// Quality / Color / ETD / MQC / QTY / Comment, sheet "per SKU" with the sizes), matches every order to the order book on MIE PO and, once the
/// planner approves, adds the new orders (and optionally updates the changed ones). Production, shipping and cancel data are never touched.
/// </summary>
public class OrderBookBuyerService
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public OrderBookBuyerService(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    /// <summary>The buyer's "production place" code that belongs to each book. Any other place (e.g. 4900) is not taken.</summary>
    public static string PlaceCode(OrderBookRegion region) => region == OrderBookRegion.SL ? "4000" : "4800";
    public static List<BuyerOrder> ForBook(OrderBookRegion region, BuyerFile file) => file.Orders.Where(o => o.Place?.Trim() == PlaceCode(region)).ToList();

    private static string Norm(string? s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", "");

    private static string? Str(object? v) => v switch
    {
        null => null,
        double d when d == Math.Floor(d) && Math.Abs(d) < 1e15 => ((long)d).ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd"),
        _ => Regex.Replace(v.ToString()!.Trim(), @"\s+", " ") is { Length: > 0 } t ? t : null,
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
        double d when d > 30000 && d < 80000 => DateOnly.FromDateTime(DateTime.FromOADate(d)),
        string s when DateTime.TryParseExact(s, new[] { "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => DateOnly.FromDateTime(d),
        _ => null,
    };

    // ------------------------------------------------------------------ read the file
    public BuyerFile Read(string path, string fileName)
    {
        var file = new BuyerFile { FileName = fileName };
        var grids = XlsxGrid.Read(path);
        XlsxGrid? ord = null; int hr = 0; Dictionary<string, int> cols = new();
        foreach (var g in grids)
        {
            for (var r = 1; r <= Math.Min(g.LastRow, 12); r++)
            {
                var c = new Dictionary<string, int>();
                for (var k = 1; k <= g.LastColumn; k++) { var n = Norm(g[r, k] as string); if (n.Length > 0 && !c.ContainsKey(n)) c[n] = k; }
                if (c.ContainsKey("po") && c.ContainsKey("model") && c.ContainsKey("qty")) { ord = g; hr = r; cols = c; break; }
            }
            if (ord != null) break;
        }
        if (ord is null) throw new InvalidDataException("This does not look like the buyer's ETD file: no sheet has the PO #, Model and QTY columns.");
        int Col(params string[] names) => names.Select(n => cols.GetValueOrDefault(n)).FirstOrDefault(i => i > 0);
        int cReg = Col("reqdate", "regdate", "orderdate"), cPlace = Col("productionplace"), cPo = Col("po"), cModel = Col("model"), cQual = Col("quality"),
            cCol = Col("color", "colour"), cEtd = Col("etd"), cMqc = Col("mqc"), cQty = Col("qty"), cCmt = Col("comment");

        if (cPlace == 0) throw new InvalidDataException("The file has no \"production place\" column, so SL (4000) and MM (4800) orders cannot be told apart.");

        // sizes per order from the "per SKU" sheet
        var sizes = new Dictionary<string, List<(string, int)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in grids.Where(x => x != ord))
        {
            var h = new Dictionary<string, int>();
            for (var k = 1; k <= g.LastColumn; k++) { var n = Norm(g[1, k] as string); if (n.Length > 0 && !h.ContainsKey(n)) h[n] = k; }
            if (!h.TryGetValue("orderno", out var sPo) || !h.TryGetValue("kvantitet", out var sQ) || !h.TryGetValue("storlek", out var sS)) continue;
            for (var r = 2; r <= g.LastRow; r++)
            {
                var po = Str(g[r, sPo]); var size = Str(g[r, sS]); var q = Num(g[r, sQ]);
                if (po is null || size is null || q is null) continue;
                if (!sizes.TryGetValue(po, out var l)) sizes[po] = l = new();
                l.Add((size, (int)Math.Round(q.Value)));
            }
            break;
        }

        // sheet header line such as "order date >= 2026-06-01 ... 2491059": the file's own grand total
        for (var k = 1; k <= ord.LastColumn; k++) if (hr > 1 && Num(ord[1, k]) is { } t && t > 1000) file.HeaderQty = (long)t;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var r = hr + 1; r <= ord.LastRow; r++)
        {
            var po = Str(ord[r, cPo]);
            if (po is null || !Regex.IsMatch(po, @"^[A-Za-z0-9\-/]{3,40}$")) continue;     // blank rows, the database-column-name row
            var model = Str(ord[r, cModel]); var qty = Num(ord[r, cQty]);
            if (model is null || qty is null) continue;
            if (!seen.Add(po)) { file.Notes.Add($"PO {po} appears more than once in the file — only the first row is used."); continue; }
            var cmt = Str(cCmt > 0 ? ord[r, cCmt] : null);
            if (cmt != null && cmt.Equals("Qlickview", StringComparison.OrdinalIgnoreCase)) cmt = null;   // export tag, not a comment
            file.Orders.Add(new BuyerOrder(po, cReg > 0 ? Date(ord[r, cReg]) : null, cEtd > 0 ? Date(ord[r, cEtd]) : null, model,
                (cQual > 0 ? Str(ord[r, cQual]) : null) ?? "", (cCol > 0 ? Str(ord[r, cCol]) : null) ?? "", (int)Math.Round(qty.Value),
                cMqc > 0 ? Str(ord[r, cMqc]) : null, cPlace > 0 ? Str(ord[r, cPlace]) : null, cmt, sizes.GetValueOrDefault(po) ?? new()));
        }
        if (file.Orders.Count == 0) throw new InvalidDataException("No orders were found in the file.");
        return file;
    }

    // ------------------------------------------------------------------ match with the order book
    private sealed record Known(Guid Id, string MiePo, DateOnly? Received, DateOnly? Required, string Model, string? Quality, string? Colour, int Qty, int CancelledQty, bool Cancelled, int Shipped, int Produced);

    private sealed record ModelInfo(decimal? Smv, string? Main, string? Category, int? CatNo);

    private async Task<Dictionary<string, ModelInfo>> ModelInfoAsync(OrderBookRegion region)
    {
        var info = new Dictionary<string, ModelInfo>(StringComparer.OrdinalIgnoreCase);
        // the latest order of each model in this book carries its SMV and categories …
        var latest = await _db.OrderBook.Where(e => e.Region == region && e.Smv > 0).OrderByDescending(e => e.RequiredDate)
            .Select(e => new { e.Model, e.Smv, e.MainCategory, e.Category, e.CategoryNumber }).Take(6000).ToListAsync();
        foreach (var e in latest) info.TryAdd(e.Model, new ModelInfo(e.Smv, e.MainCategory, e.Category, e.CategoryNumber));
        // … and the Order Book Master wins when it knows the model
        foreach (var m in await _db.OrderBookMasters.Where(m => m.Kind == ObMasterKind.Model && m.Active).ToListAsync())
        {
            var smv = region == OrderBookRegion.SL ? m.Smv ?? m.SmvIntl : m.SmvIntl ?? m.Smv;
            info.TryGetValue(m.Name, out var old);
            info[m.Name] = new ModelInfo(smv ?? old?.Smv, m.MainCategory ?? old?.Main, m.Category ?? old?.Category, m.CategoryNumber ?? old?.CatNo);
        }
        return info;
    }

    public async Task<List<BuyerRow>> MatchAsync(OrderBookRegion region, BuyerFile file)
    {
        var known = (await _db.OrderBook.AsNoTracking().Where(e => e.Region == region)
            .Select(e => new Known(e.Id, e.MiePo, e.ReceivedDate, e.RequiredDate, e.Model, e.Quality, e.Colour, e.Qty, e.CancelledQty, e.Cancelled, e.ShippedQty, e.ProducedQty)).ToListAsync())
            .GroupBy(k => k.MiePo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var models = await ModelInfoAsync(region);
        var orders = ForBook(region, file);
        var rows = new List<BuyerRow>(orders.Count);
        static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        static string D(DateOnly? d) => d?.ToString("dd-MMM-yy", CultureInfo.InvariantCulture) ?? "(blank)";

        foreach (var o in orders)
        {
            var row = new BuyerRow { Order = o };
            if (o.Etd is null) row.Warnings.Add("No ETD in the buyer file");
            if (o.Qty <= 0) row.Warnings.Add("Quantity is zero");
            if (o.Sizes.Count > 0 && o.SizeTotal != o.Qty) row.Warnings.Add($"Sizes add up to {o.SizeTotal:N0}, order says {o.Qty:N0}");

            if (!known.TryGetValue(o.Po, out var k))
            {
                row.State = BuyerState.New;
                if (models.TryGetValue(o.Model, out var mi)) { row.Smv = mi.Smv; row.Category = mi.Category ?? mi.Main; }
                if (row.Smv is null or 0) row.Warnings.Add("Model has no SMV yet — minutes will show 0 until it is set");
            }
            else
            {
                row.EntryId = k.Id;
                row.BookStatus = k.Cancelled ? "Cancelled" : k.Shipped >= k.Qty && k.Qty > 0 ? "Shipped" : k.Produced > 0 ? "In production" : "Open";
                var original = k.Qty + k.CancelledQty;      // a part-cancel lowers Qty but the buyer still quotes the original
                if (original != o.Qty) row.Changes.Add(new("QTY", original.ToString("N0"), o.Qty.ToString("N0")));
                if (o.Etd is { } etd && k.Required != etd) row.Changes.Add(new("REQ DATE", D(k.Required), D(etd)));
                if (!Same(k.Model, o.Model)) row.Changes.Add(new("MODEL", k.Model, o.Model));
                if (!Same(k.Quality, o.Quality)) row.Changes.Add(new("QUALITY", k.Quality, o.Quality));
                if (!Same(k.Colour, o.Colour)) row.Changes.Add(new("COLOUR", k.Colour, o.Colour));
                if (k.Received is null && o.Registered != null) row.Changes.Add(new("RECEVIED DATE", D(null), D(o.Registered)));
                row.State = k.Cancelled ? BuyerState.Cancelled : row.Changes.Count > 0 ? BuyerState.Changed : BuyerState.Matched;
                if (k.Cancelled) row.Warnings.Add("Cancelled in the order book but still in the buyer's file");
                if (row.Changes.Any(c => c.Field == "QTY") && o.Qty < k.Shipped) row.Warnings.Add($"Buyer quantity is below the {k.Shipped:N0} already shipped");
            }
            rows.Add(row);
        }
        return rows;
    }

    // ------------------------------------------------------------------ approve
    /// <param name="addNew">New orders to add: when true every new order except <paramref name="newEx"/>, when false only those in <paramref name="newEx"/>.</param>
    /// <param name="updAll">Same rule for the changed orders.</param>
    public async Task<BuyerApproveResult> ApproveAsync(OrderBookRegion region, BuyerFile file, bool addNew, ISet<string> newEx, bool updAll, ISet<string> updEx, IDictionary<string, string>? d365 = null)
    {
        var rows = await MatchAsync(region, file);
        var models = await ModelInfoAsync(region);
        bool Pick(bool all, ISet<string> ex, string po) => all ? !ex.Contains(po) : ex.Contains(po);
        var src = Cut("Buyer file: " + file.FileName, 100);
        int added = 0, updated = 0, skipped = 0;

        var toAdd = rows.Where(r => r.State == BuyerState.New && Pick(addNew, newEx, r.Order.Po)).ToList();
        var missing = toAdd.Where(r => string.IsNullOrWhiteSpace(d365 != null && d365.TryGetValue(r.Order.Po, out var dv) ? dv : null)).Select(r => r.Order.Po).ToList();
        if (missing.Count > 0) throw new InvalidOperationException($"D365 PO is required for every new order. Missing for {missing.Count:N0} order(s), e.g. PO {string.Join(", ", missing.Take(5))}.");
        foreach (var r in toAdd)
        {
            var o = r.Order; models.TryGetValue(o.Model, out var mi);
            _db.OrderBook.Add(new OrderBookEntry
            {
                Region = region, MiePo = o.Po, D365Po = Cut(d365![o.Po].Trim(), 40), Segment = "Main", ReceivedDate = o.Registered, RequiredDate = o.Etd,
                StandardLeadDays = OrderBookRules.DefaultLeadDays(region), Model = Cut(o.Model, 60)!, Quality = Cut(o.Quality, 60), Colour = Cut(o.Colour, 60),
                Qty = Math.Max(0, o.Qty), Mqc = Cut(o.Mqc, 60), Comments = Cut(o.Comment, 500), SourceSheet = src,
                Smv = mi?.Smv ?? 0, MainCategory = Cut(mi?.Main, 80), Category = Cut(mi?.Category, 80), CategoryNumber = mi?.CatNo,
            });
            added++;
        }

        var ids = rows.Where(r => r.State == BuyerState.Changed && Pick(updAll, updEx, r.Order.Po)).Select(r => r.EntryId!.Value).ToList();
        var entries = ids.Count == 0 ? new() : await _db.OrderBook.Where(e => ids.Contains(e.Id)).ToListAsync();
        var byId = entries.ToDictionary(e => e.Id);
        foreach (var r in rows.Where(r => r.State == BuyerState.Changed && Pick(updAll, updEx, r.Order.Po)))
        {
            if (!byId.TryGetValue(r.EntryId!.Value, out var e)) { skipped++; continue; }
            var o = r.Order;
            var before = new { e.MiePo, e.Model, e.Quality, e.Colour, e.Qty, e.CancelledQty, e.RequiredDate, e.ReceivedDate };
            if (r.Changes.Any(c => c.Field == "QTY")) e.Qty = Math.Max(1, o.Qty - e.CancelledQty);
            if (o.Etd != null) e.RequiredDate = o.Etd;
            e.Model = Cut(o.Model, 60)!; e.Quality = Cut(o.Quality, 60) ?? e.Quality; e.Colour = Cut(o.Colour, 60) ?? e.Colour;
            e.ReceivedDate ??= o.Registered; e.Mqc = Cut(o.Mqc, 60) ?? e.Mqc;
            _audit.Record("OrderBook", e.Id.ToString(), Cut($"Updated {OrderBookRules.Slug(region)} order MIE PO {e.MiePo} from buyer file ({string.Join(", ", r.Changes.Select(c => c.Field))})", 100)!, "Update",
                before: before, after: new { e.MiePo, e.Model, e.Quality, e.Colour, e.Qty, e.CancelledQty, e.RequiredDate, e.ReceivedDate });
            updated++;
        }
        skipped += rows.Count - toAdd.Count - updated - skipped;
        _audit.Record("OrderBook", null, Cut($"Buyer file approved ({OrderBookRules.Slug(region)}): {added} orders added, {updated} updated", 100)!, "Import");
        await _db.SaveChangesAsync();
        return new(added, updated, skipped);
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
