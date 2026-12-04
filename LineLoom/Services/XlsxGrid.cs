using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LineLoom.Services;

/// <summary>
/// One worksheet as plain values (double, string, DateTime, bool or null), 1-based like Excel.
/// Read with the OpenXML SDK streaming reader: it takes the values Excel last saved (never re-evaluates formulas)
/// and copes with workbooks full of pivots, tables and odd formatting that ClosedXML refuses to open.
/// </summary>
public sealed class XlsxGrid
{
    public string Name { get; init; } = "";
    private readonly List<object?[]> _rows = new();
    public int LastRow => _rows.Count;
    public int LastColumn { get; private set; }

    public object? this[int row, int col] => row >= 1 && row <= _rows.Count && col >= 1 && col <= _rows[row - 1].Length ? _rows[row - 1][col - 1] : null;

    public const int MaxColumns = 250;   // some sheets carry formatting out to column XFD

    public static List<XlsxGrid> Read(string path, Func<string, bool>? includeSheet = null)
    {
        using var doc = SpreadsheetDocument.Open(path, false);
        var wb = doc.WorkbookPart ?? throw new InvalidDataException("Not an Excel workbook.");
        var sst = wb.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToArray() ?? Array.Empty<string>();
        var dateStyles = DateStyles(wb);
        var list = new List<XlsxGrid>();
        foreach (var sheet in wb.Workbook.Sheets?.Elements<Sheet>() ?? Enumerable.Empty<Sheet>())
        {
            var name = sheet.Name?.Value ?? "";
            if (includeSheet != null && !includeSheet(name)) continue;
            if (sheet.Id?.Value is not { } rid || wb.GetPartById(rid) is not WorksheetPart wsp) continue;   // chart sheets etc.
            var g = new XlsxGrid { Name = name };
            using var reader = OpenXmlReader.Create(wsp);
            while (reader.Read())
            {
                if (reader.ElementType != typeof(Row) || !reader.IsStartElement) continue;
                var row = (Row)reader.LoadCurrentElement()!;
                var r = (int)(row.RowIndex?.Value ?? (uint)(g._rows.Count + 1));
                if (r > 1_048_576) continue;
                var cells = new object?[0];
                var next = 1;
                foreach (var c in row.Elements<Cell>())
                {
                    var col = c.CellReference?.Value is { } refs ? ColumnOf(refs) : next;
                    next = col + 1;
                    if (col > MaxColumns) break;
                    var v = Value(c, sst, dateStyles);
                    if (v is null) continue;
                    if (cells.Length < col) Array.Resize(ref cells, col);
                    cells[col - 1] = v;
                }
                while (g._rows.Count < r - 1) g._rows.Add(Array.Empty<object?>());
                if (g._rows.Count < r) g._rows.Add(cells); else g._rows[r - 1] = cells;
                if (cells.Length > g.LastColumn) g.LastColumn = cells.Length;
            }
            while (g._rows.Count > 0 && g._rows[^1].All(x => x is null)) g._rows.RemoveAt(g._rows.Count - 1);
            list.Add(g);
        }
        return list;
    }

    private static int ColumnOf(string cellRef)
    {
        var n = 0;
        foreach (var ch in cellRef) { if (ch is >= 'A' and <= 'Z') n = n * 26 + (ch - 'A' + 1); else if (ch is >= 'a' and <= 'z') n = n * 26 + (ch - 'a' + 1); else break; }
        return n;
    }

    private static object? Value(Cell c, string[] sst, HashSet<uint> dateStyles)
    {
        var raw = c.CellValue?.Text;
        var t = c.DataType?.Value;
        if (t == CellValues.InlineString) return Clean(c.InlineString?.InnerText);
        if (raw is null) return null;
        if (t == CellValues.SharedString) return int.TryParse(raw, out var i) && i >= 0 && i < sst.Length ? Clean(sst[i]) : null;
        if (t == CellValues.Boolean) return raw == "1";
        if (t == CellValues.Error) return null;
        if (t == CellValues.String) return Clean(raw);
        if (t == CellValues.Date) return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return Clean(raw);
        if (c.StyleIndex?.Value is { } s && dateStyles.Contains(s) && d > 0 && d < 2_958_465) return DateTime.FromOADate(d);
        return d;
    }

    private static string? Clean(string? s) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s; }

    /// <summary>Cell style indexes whose number format shows a date.</summary>
    private static HashSet<uint> DateStyles(WorkbookPart wb)
    {
        var set = new HashSet<uint>();
        var ss = wb.WorkbookStylesPart?.Stylesheet;
        if (ss?.CellFormats is null) return set;
        var custom = ss.NumberingFormats?.Elements<NumberingFormat>()
            .Where(n => n.NumberFormatId?.Value != null && n.FormatCode?.Value != null)
            .ToDictionary(n => n.NumberFormatId!.Value, n => IsDateFormat(n.FormatCode!.Value!)) ?? new();
        uint i = 0;
        foreach (var cf in ss.CellFormats.Elements<CellFormat>())
        {
            var id = cf.NumberFormatId?.Value ?? 0;
            if ((id >= 14 && id <= 22) || (id >= 45 && id <= 47) || (custom.TryGetValue(id, out var isDate) && isDate)) set.Add(i);
            i++;
        }
        return set;
    }

    private static bool IsDateFormat(string code)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "").ToLowerInvariant();
        return s.Contains('d') || s.Contains('y') || (s.Contains('m') && !s.Contains('0') && !s.Contains('#'));
    }
}
