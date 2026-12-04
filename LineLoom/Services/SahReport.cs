using System.Globalization;
using System.Text.RegularExpressions;
using LineLoom.Domain;

namespace LineLoom.Services;

/// <summary>One PO + style of the monthly SAH report, all sewing lines added together.</summary>
public record SahLine(string Po, string Style, int Pcs, int Components, string Factories, string Lines);

public record SahFile(string Sheet, string Title, List<SahLine> Rows);

public enum SahState { Ready, Over, Same, StyleDiffers, NotFound }

/// <summary>The month's pieces for one order-book line: what is there now and what the report would put there.</summary>
public record SahAllocation(OrderBookEntry Entry, int Current, int New);

public record SahMatch(string Key, SahLine Line, SahState State, List<SahAllocation> Allocations);

/// <summary>
/// Reads the factory's "Monthly SAH" workbook: the tab named after the month, with the columns
/// Factory, CUSTOMER, STYLE, ORDER, L, … PCS, Comp. — the data ends at the TOTAL row.
/// </summary>
public static class SahReport
{
    public static SahFile Read(string path, DateOnly month)
    {
        var name = month.ToString("MMMM", CultureInfo.InvariantCulture);
        var grid = XlsxGrid.Read(path, s => s.Trim().StartsWith(name[..3], StringComparison.OrdinalIgnoreCase)).FirstOrDefault()
            ?? throw new InvalidDataException($"The workbook has no \"{name}\" tab. Check the month you picked.");

        int header = 0, factory = 0, style = 0, order = 0, line = 0, pcs = 0, comp = 0;
        for (var r = 1; r <= Math.Min(20, grid.LastRow) && header == 0; r++)
        {
            var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var c = 1; c <= grid.LastColumn; c++) if (grid[r, c] is string s) cols.TryAdd(s.Trim(), c);
            if (!cols.TryGetValue("ORDER", out order) || !cols.TryGetValue("STYLE", out style) || !cols.TryGetValue("PCS", out pcs)) continue;
            header = r;
            factory = cols.GetValueOrDefault("Factory"); line = cols.GetValueOrDefault("L"); comp = cols.GetValueOrDefault("Comp.");
        }
        if (header == 0) throw new InvalidDataException($"The \"{grid.Name}\" tab has no header row with STYLE, ORDER and PCS.");

        var title = "";
        for (var r = 1; r < header; r++) if (grid[r, 1] is string t && t.Contains("MONTH", StringComparison.OrdinalIgnoreCase)) title = t;
        // a report for another month or year must not be written into the picked one
        var m = Regex.Match(title, @"MONTH\s+OF\s+([A-Za-z]+)\W+(\d{4})", RegexOptions.IgnoreCase);
        if (m.Success && (!name.StartsWith(m.Groups[1].Value[..Math.Min(3, m.Groups[1].Length)], StringComparison.OrdinalIgnoreCase) || m.Groups[2].Value != month.Year.ToString()))
            throw new InvalidDataException($"This report is for {m.Groups[1].Value} {m.Groups[2].Value}, but you picked {month:MMMM yyyy}.");

        var raw = new List<(string Po, string Style, int Pcs, int Comp, string Factory, string Line)>();
        for (var r = header + 1; r <= grid.LastRow; r++)
        {
            if (Enumerable.Range(1, 4).Any(c => Text(grid[r, c]).Equals("TOTAL", StringComparison.OrdinalIgnoreCase))) break;
            var po = Key(Text(grid[r, order]));
            if (po == "") continue;
            raw.Add((po, Text(grid[r, style]), Number(grid[r, pcs]), comp > 0 ? Number(grid[r, comp]) : 0,
                factory > 0 ? Text(grid[r, factory]) : "", line > 0 ? Text(grid[r, line]) : ""));
        }
        var rows = raw.GroupBy(x => (x.Po, Style: Key(x.Style)))
            .Select(g => new SahLine(g.Key.Po, g.First().Style, g.Sum(x => x.Pcs), g.Sum(x => x.Comp),
                string.Join(", ", g.Select(x => x.Factory).Where(x => x != "").Distinct()),
                string.Join(", ", g.Select(x => x.Line).Where(x => x != "").Distinct())))
            .Where(x => x.Pcs > 0 || x.Components > 0)
            .OrderBy(x => x.Po).ThenBy(x => x.Style).ToList();
        if (rows.Count == 0) throw new InvalidDataException($"No sewing rows found on the \"{grid.Name}\" tab.");
        return new SahFile(grid.Name, title, rows);
    }

    /// <summary>
    /// Matches on PO (MIE PO or D365 PO) and style = model. Several order lines for the same PO and model (colours)
    /// are filled in required-date order; anything above the order quantity goes on the last line and is flagged.
    /// </summary>
    public static List<SahMatch> Match(SahFile file, IReadOnlyCollection<OrderBookEntry> book, DateOnly month)
    {
        var byPo = book.SelectMany(e => new[] { Key(e.MiePo), Key(e.D365Po) }.Where(k => k != "").Distinct().Select(k => (k, e)))
            .ToLookup(x => x.k, x => x.e);
        var result = new List<SahMatch>();
        foreach (var l in file.Rows.Where(x => x.Pcs > 0))
        {
            var id = l.Po + "|" + Key(l.Style);
            var samePo = byPo[l.Po].ToList();
            var lines = samePo.Where(e => SameStyle(e.Model, l.Style)).OrderBy(e => e.RequiredDate ?? DateOnly.MaxValue).ThenBy(e => e.Colour).ToList();
            if (lines.Count == 0) { result.Add(new(id, l, samePo.Count == 0 ? SahState.NotFound : SahState.StyleDiffers, new())); continue; }

            var left = l.Pcs; var over = false; var allocations = new List<SahAllocation>();
            for (var i = 0; i < lines.Count; i++)
            {
                var e = lines[i];
                var current = e.Months.Where(x => x.Month == month).Sum(x => x.Qty);
                var room = Math.Max(0, e.Qty - (e.ProducedQty - current));
                var take = i == lines.Count - 1 ? left : Math.Min(left, room);
                if (take > room) over = true;
                left -= take;
                allocations.Add(new(e, current, take));
            }
            var state = allocations.All(a => a.Current == a.New) ? SahState.Same : over ? SahState.Over : SahState.Ready;
            result.Add(new(id, l, state, allocations));
        }
        return result;
    }

    private static bool SameStyle(string model, string style)
    {
        string m = Key(model), s = Key(style);
        return s != "" && (m == s || (m.StartsWith(s) && !char.IsLetterOrDigit(m[s.Length])));
    }

    public static string Key(string? s) => Regex.Replace(s ?? "", @"\s+", "").ToUpperInvariant();
    private static string Text(object? v) => v switch { null => "", double d => d.ToString("0.##", CultureInfo.InvariantCulture), _ => v.ToString()!.Trim() };
    private static int Number(object? v) => v switch { double d => (int)Math.Round(d), string s when int.TryParse(s, out var i) => i, _ => 0 };
}
