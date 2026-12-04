using System.Globalization;
using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

public record ImportError(int Row, string Message);
public record ImportResult(int Created, int Updated, List<ImportError> Errors)
{
    public bool Success => Errors.Count == 0;
}

/// <summary>
/// OR-02: Excel order import, laid out like the prototype's sample template: one row per size; rows with the same
/// Buyer + Style + Buyer PO + Color make one order (rows with the same OCS No inside it make one PO line).
/// Every row is validated first; if any row is invalid NOTHING is saved and every row error is reported (TC-040).
/// Re-importing replaces that order's PO lines and sizes (TC-041: the order key stays the same).
/// </summary>
public class OrderImportService
{
    /// <summary>The sample template's columns, in order.</summary>
    public static readonly string[] Columns =
    {
        "Type of Order", "Buyer", "Style", "Season", "Buyer PO", "Color", "Product Type", "SMV", "OCS No", "Tolerance %",
        "Shipment Mode", "Destination", "Delivery Date", "Order Date", "Size", "Order Qty",
    };
    private static readonly string[] Required = { "typeoforder", "buyer", "style", "buyerpo", "color", "producttype", "smv", "deliverydate", "size", "orderqty" };

    /// <summary>Header key: lower case letters and digits only ("Tolerance %" → "tolerance").</summary>
    public static string Key(string header) => new string((header ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public OrderImportService(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    /// <summary>Sample template: header row, drop-downs for Type of Order / Buyer / Product Type, and DD/MM/YYYY date columns.</summary>
    public static byte[] TemplateWorkbook(IEnumerable<string> buyers, IEnumerable<string> productTypes)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Sheet0");
        var widths = new[] { 14, 18, 10, 10, 12, 12, 16, 8, 12, 12, 14, 14, 14, 14, 8, 10 };
        for (var i = 0; i < Columns.Length; i++) { ws.Cell(1, i + 1).Value = Columns[i]; ws.Column(i + 1).Width = widths[i]; }
        ws.Row(1).Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);
        ws.Range("M2:N1000").Style.DateFormat.Format = "dd/mm/yyyy";
        var lists = wb.AddWorksheet("DROP_DOWN_LIST");
        void List(string col, IReadOnlyList<string> values, string target)
        {
            if (values.Count == 0) return;
            for (var r = 0; r < values.Count; r++) lists.Cell(r + 1, col).Value = values[r];
            ws.Range(target).CreateDataValidation().List(lists.Range($"{col}1:{col}{values.Count}"), true);
        }
        List("A", new[] { "PROVISIONAL", "CONFIRMED" }, "A2:A1000");
        List("B", buyers.ToList(), "B2:B1000");
        List("G", productTypes.ToList(), "G2:G1000");
        lists.Visibility = XLWorksheetVisibility.Hidden;
        using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }

    private sealed record Row(int N, Dictionary<string, string> V);

    /// <summary>Reads an .xlsx or .csv into (row number, column -> value) pairs; used by every upload screen.</summary>
    public static List<(int Row, Dictionary<string, string> Values)> ReadRows(Stream file, string fileName)
        => (fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? ReadCsv(file) : ReadXlsx(file)).Select(r => (r.N, r.V)).ToList();

    public static bool ParseDate(string s, out DateOnly d) => TryDate(s, out d);

    private sealed record Parsed(Row R, MasterAttribute Buyer, MasterAttribute Product, string Key, OrderType Type, DateOnly Delivery, DateOnly? OrderDate,
        decimal Smv, decimal Tol, int Qty, string Size, string Ocs);

    public async Task<ImportResult> ImportAsync(Stream file, string fileName)
    {
        var raw = ReadXlsx(file);
        if (raw.Count == 0) return new ImportResult(0, 0, new() { new ImportError(0, "The file has no data rows.") });
        // normalise the headers so "Buyer PO", "BuyerPO" and "buyer po" all work
        var rows = raw.Select(r => new Row(r.N, r.V.GroupBy(kv => Key(kv.Key)).ToDictionary(g => g.Key, g => g.First().Value))).ToList();
        var missing = Required.Where(k => !rows[0].V.ContainsKey(k)).ToList();
        if (missing.Count > 0)
            return new ImportResult(0, 0, new() { new ImportError(1, $"Columns missing from the file: {string.Join(", ", missing.Select(k => Columns.First(c => Key(c) == k)))}. Please use the sample template.") });

        var errors = new List<ImportError>();
        var buyers = await _db.Attributes.Where(a => a.Type == "BUYER").ToListAsync();
        var products = await _db.Attributes.Where(a => a.Type == "PRODUCT_TYPE").ToListAsync();
        MasterAttribute? Find(List<MasterAttribute> l, string v) =>
            l.FirstOrDefault(a => a.Code.Equals(v, StringComparison.OrdinalIgnoreCase) || a.Name.Equals(v, StringComparison.OrdinalIgnoreCase));

        var parsed = new List<Parsed>();
        foreach (var r in rows)
        {
            string G(string k) => r.V.TryGetValue(k, out var v) ? (v ?? "").Trim() : "";
            void E(string m) => errors.Add(new(r.N, m));
            var typeText = G("typeoforder") == "" ? "CONFIRMED" : G("typeoforder").ToUpperInvariant();
            if (typeText is not ("PROVISIONAL" or "CONFIRMED")) { E("Type of Order must be PROVISIONAL or CONFIRMED"); continue; }
            var buyer = Find(buyers, G("buyer")); if (buyer is null) { E($"unknown buyer \"{G("buyer")}\""); continue; }
            if (G("style") == "" || G("buyerpo") == "" || G("color") == "") { E("Style, Buyer PO and Color are required"); continue; }
            var prod = Find(products, G("producttype")); if (prod is null) { E($"unknown product type \"{G("producttype")}\""); continue; }
            if (G("deliverydate") == "" || !TryDate(G("deliverydate"), out var delivery)) { E("Delivery Date is required (DD/MM/YYYY)"); continue; }
            DateOnly? od = null;
            if (G("orderdate") != "") { if (TryDate(G("orderdate"), out var o)) od = o; else { E("Order Date is not a valid date (DD/MM/YYYY)"); continue; } }
            if (!int.TryParse(G("orderqty"), NumberStyles.Number, CultureInfo.InvariantCulture, out var qty) || qty <= 0
                || !decimal.TryParse(G("smv"), NumberStyles.Number, CultureInfo.InvariantCulture, out var smv) || smv <= 0) { E("Order Qty and SMV must be numbers > 0"); continue; }
            decimal tol = 0;
            if (G("tolerance") != "" && (!decimal.TryParse(G("tolerance").Replace("%", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out tol) || tol < 0)) { E("Tolerance % must be a number"); continue; }
            var key = $"{buyer.Code}:{G("style")}:{G("buyerpo")}:{G("color")}".ToUpperInvariant();
            parsed.Add(new Parsed(r, buyer, prod, key, typeText == "PROVISIONAL" ? OrderType.Provisional : OrderType.Confirmed, delivery, od, smv, tol, qty,
                G("size") == "" ? "-" : G("size"), G("ocsno")));
        }
        if (errors.Count > 0) return new ImportResult(0, 0, errors);

        int created = 0, updated = 0;
        foreach (var g in parsed.GroupBy(p => p.Key))
        {
            var first = g.First();
            string V(string k) => first.R.V.TryGetValue(k, out var v) ? (v ?? "").Trim() : "";
            var order = await _db.Orders.Include(o => o.Products).Include(o => o.PoLines).Include(o => o.Sizes).FirstOrDefaultAsync(o => o.OrderKey == g.Key);
            var isNew = order is null;
            if (order is null) { order = new OrderHeader { OrderKey = g.Key, BuyerId = first.Buyer.Id }; _db.Orders.Add(order); created++; }
            else updated++;
            // quantity / delivery / SMV before the re-import, to flag a planned order whose items changed
            var before = isNew ? null : new { Qty = order.PoLines.Sum(p => p.OrderQty), Delivery = order.PoLines.Select(p => (DateOnly?)p.DeliveryDate).Min(),
                Smv = order.Products.FirstOrDefault(x => x.ProductTypeId == first.Product.Id)?.Smv };
            order.TypeOfOrder = first.Type; order.BuyerId = first.Buyer.Id; order.Style = V("style"); order.BuyerPo = V("buyerpo"); order.Color = V("color");
            if (V("season") != "") order.Season = V("season");

            var prod = order.Products.FirstOrDefault(x => x.ProductTypeId == first.Product.Id);
            if (prod is null) _db.OrderProducts.Add(new OrderProduct { OrderId = order.Id, ProductTypeId = first.Product.Id, Smv = first.Smv });
            else prod.Smv = first.Smv;

            // the file is the whole order: its PO lines and sizes are replaced
            _db.OrderPoLines.RemoveRange(order.PoLines); _db.OrderSizes.RemoveRange(order.Sizes);
            foreach (var po in g.GroupBy(p => p.Ocs, StringComparer.OrdinalIgnoreCase))
            {
                var f = po.First();
                string PV(string k) => f.R.V.TryGetValue(k, out var v) ? (v ?? "").Trim() : "";
                var q = po.Sum(x => x.Qty);
                _db.OrderPoLines.Add(new OrderPoLine
                {
                    OrderId = order.Id, OcsNo = f.Ocs, Destination = PV("destination") == "" ? null : PV("destination"),
                    ShipmentMode = (PV("shipmentmode") == "" ? "SEA" : PV("shipmentmode")).ToUpperInvariant(),
                    DeliveryDate = f.Delivery, OrderDate = f.OrderDate ?? Clock.Today, TolerancePct = f.Tol, OrderQty = q, ShippableQty = q,
                });
            }
            var seq = 0;
            foreach (var sz in g.GroupBy(p => p.Size, StringComparer.OrdinalIgnoreCase))
                _db.OrderSizes.Add(new OrderSize { OrderId = order.Id, Size = sz.First().Size, Qty = sz.Sum(x => x.Qty), Seq = ++seq });
            if (before != null && (before.Qty != g.Sum(x => x.Qty) || before.Delivery != g.Min(x => x.Delivery) || before.Smv != first.Smv)
                && await _db.Strips.AnyAsync(x => x.Opl!.OrderId == order.Id))
                order.ItemsUpdated = true;
            _audit.Record("Order", order.Id.ToString(), isNew ? "Imported order" : "Re-imported order", isNew ? "CREATE" : "UPDATE",
                $"{g.Count()} size row(s), {g.Sum(x => x.Qty):N0} pcs from {fileName}", order);
        }
        await _db.SaveChangesAsync();
        return new ImportResult(created, updated, errors);
    }

    private static bool TryDate(string s, out DateOnly d)
    {
        if (DateOnly.TryParseExact(s, new[] { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-dd", "yyyy-M-d", "dd.MM.yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return true;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial > 20000 && serial < 80000)
        { d = DateOnly.FromDateTime(DateTime.FromOADate(serial)); return true; }
        d = default; return false;
    }

    private static List<Row> ReadXlsx(Stream s)
    {
        using var wb = new XLWorkbook(s);
        var ws = wb.Worksheets.First();
        var used = ws.RangeUsed(); if (used is null) return new();
        var headers = ws.Row(1).CellsUsed().ToDictionary(c => c.Address.ColumnNumber, c => c.GetString().Trim());
        var rows = new List<Row>();
        for (var r = 2; r <= used.LastRow().RowNumber(); r++)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (col, name) in headers)
            {
                var c = ws.Cell(r, col);
                d[name] = c.DataType == XLDataType.DateTime ? DateOnly.FromDateTime(c.GetDateTime()).ToString("dd-MM-yyyy") : c.GetString();
            }
            if (d.Values.All(string.IsNullOrWhiteSpace)) continue;
            rows.Add(new Row(r, d));
        }
        return rows;
    }

    private static List<Row> ReadCsv(Stream s)
    {
        using var sr = new StreamReader(s);
        var lines = new List<string>(); string? l; while ((l = sr.ReadLine()) != null) lines.Add(l);
        if (lines.Count < 2) return new();
        var headers = Split(lines[0]);
        var rows = new List<Row>();
        for (var i = 1; i < lines.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = Split(lines[i]);
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Count; c++) d[headers[c].Trim()] = c < cells.Count ? cells[c] : "";
            rows.Add(new Row(i + 1, d));
        }
        return rows;
    }

    private static List<string> Split(string line)
    {
        var res = new List<string>(); var sb = new System.Text.StringBuilder(); var q = false;
        foreach (var ch in line)
        {
            if (ch == '"') q = !q;
            else if (ch == ',' && !q) { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        res.Add(sb.ToString()); return res;
    }
}
