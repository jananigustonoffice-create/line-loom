using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Globalization;

namespace LineLoom.Domain;

/// <summary>One sewing line of the production plan (one sheet of the planners' PROD.PLAN workbook) and the figures its formulas used.</summary>
public class PlanLine : Entity
{
    /// <summary>SL or MM plan.</summary>
    public OrderBookRegion Region { get; set; }
    [MaxLength(60)] public string Factory { get; set; } = "";
    /// <summary>Where this factory's cutting is done when it is not at the factory itself; empty = cut here; null = not set yet.</summary>
    [MaxLength(100)] public string? CutAt { get; set; }
    [MaxLength(40)] public string Name { get; set; } = "";
    public int Operators { get; set; } = 40;
    /// <summary>Working minutes of one operator per day.</summary>
    public int Minutes { get; set; } = 540;
    /// <summary>Attendance factor (the 0.96 of the sheet).</summary>
    public decimal Attendance { get; set; } = 0.96m;
    /// <summary>Calendar days per working day (the 1.14 of the sheet, which covers non-working days).</summary>
    public decimal Spread { get; set; } = 1.14m;
    public decimal Efficiency { get; set; } = 0.75m;
    /// <summary>Set only when the line is free from a later date; otherwise the plan runs from today.</summary>
    public DateOnly? FreeFrom { get; set; }
    // the day numbers of the date formulas, per line (the planners change them in Line settings)
    /// <summary>Input = previous Output − this.</summary>
    public int InputBefore { get; set; } = 2;
    /// <summary>Cut = Input − this.</summary>
    public int CutBefore { get; set; } = 7;
    /// <summary>Marker ready date = Cut − this.</summary>
    public int MarkerBefore { get; set; } = 10;
    /// <summary>Stock = Output + this.</summary>
    public int StockAfter { get; set; } = 4;
    /// <summary>EXW and ACT ETD = Output + this.</summary>
    public int ExFactoryAfter { get; set; } = 7;
    /// <summary>Date = ETD − this.</summary>
    public int DueBefore { get; set; } = 7;
    /// <summary>Excel sync: the MIE PO of the first order mirrored from the planners' sheet (the opening balance). Orders above it are history and are never imported.</summary>
    [MaxLength(40)] public string? SyncAnchorPo { get; set; }
    /// <summary>Which occurrence (0 = first) of <see cref="SyncAnchorPo"/> on the sheet is the start, as the same PO can appear twice.</summary>
    public int SyncAnchorNo { get; set; }
    public List<PlanRow> Rows { get; set; } = new();
}

/// <summary>One order on a line, in sewing sequence. Dates are never stored: they are worked out from the sequence every time.</summary>
public class PlanRow : Entity
{
    public Guid LineId { get; set; }
    public PlanLine? Line { get; set; }
    public int Seq { get; set; }
    [MaxLength(30)] public string? Ct { get; set; }
    [MaxLength(60)] public string? Cust { get; set; }
    [MaxLength(30)] public string? Prio { get; set; }
    [MaxLength(80)] public string? Specification { get; set; }
    [MaxLength(40)] public string? MiePo { get; set; }
    [MaxLength(40)] public string? D365Po { get; set; }
    [MaxLength(60)] public string Model { get; set; } = "";
    [MaxLength(100)] public string? Description { get; set; }
    [MaxLength(60)] public string? FabricQul { get; set; }
    [MaxLength(60)] public string? Color { get; set; }
    public decimal Smv { get; set; }
    public DateOnly? Etd { get; set; }
    [MaxLength(30)] public string? Confirmed { get; set; }
    [MaxLength(30)] public string? Exw { get; set; }
    public int Qty { get; set; }
    public decimal? PlannedEff { get; set; }
    /// <summary>Efficiency used for the dates; the line's figure when empty.</summary>
    public decimal? Eff { get; set; }
    /// <summary>Operators on this order; the line's figure when empty.</summary>
    public int? Operators { get; set; }
    /// <summary>The dates the planners' sheet shows for a finished order, kept as they are (history); empty for open orders, which are worked out.</summary>
    public DateOnly? SheetMarker { get; set; }
    public DateOnly? SheetCut { get; set; }
    public DateOnly? SheetInput { get; set; }
    public DateOnly? SheetOutput { get; set; }
    public DateOnly? SheetStock { get; set; }
    public decimal? SheetDays { get; set; }
    [NotMapped] public bool HasSheetDates => SheetMarker != null || SheetCut != null || SheetInput != null || SheetOutput != null || SheetStock != null;

    /// <summary>Working minutes of one operator per day on this order; the line's figure when empty (the sheet's day formula can use its own).</summary>
    public int? Minutes { get; set; }
    /// <summary>The "+1", "+2" of the sheet: style change, learning or waiting days.</summary>
    public decimal ExtraDays { get; set; }
    public int CutQty { get; set; }
    public int InputQty { get; set; }
    public int OutputQty { get; set; }
    // cutting tracker (CutFlow): totals dispatched and received when the cutting is done at another factory
    public int SentQty { get; set; }
    public int ReceivedQty { get; set; }
    /// <summary>Feed date fixed by the cutting schedule; the line plan's Input date when empty.</summary>
    public DateOnly? FeedDate { get; set; }
    /// <summary>Ticked on the tracker; empty follows the Fab box of the plan.</summary>
    public bool? FabricReady { get; set; }
    public bool MarkerReady { get; set; }
    [MaxLength(60)] public string? TransferRef { get; set; }
    /// <summary>The factory the cut bundles are transferred to.</summary>
    [MaxLength(100)] public string? TransferFactory { get; set; }
    /// <summary>The line the cut bundles are transferred to.</summary>
    [MaxLength(100)] public string? TransferLine { get; set; }
    [MaxLength(300)] public string? CutRemark { get; set; }
    /// <summary>Recovery plan: the date a late order will be caught up.</summary>
    public DateOnly? RecoveryDate { get; set; }
    /// <summary>The days cutting was completed, the bundles were dispatched and they were received.</summary>
    public DateOnly? CutDoneDate { get; set; }
    public DateOnly? SentDate { get; set; }
    public DateOnly? ReceivedDate { get; set; }
    /// <summary>Materials sheet of the cutting workbook, and who is responsible for the order.</summary>
    public DateOnly? MarkerPlan { get; set; }
    [MaxLength(200)] public string? FabricNote1 { get; set; }
    [MaxLength(200)] public string? FabricNote2 { get; set; }
    [MaxLength(200)] public string? TrimNote { get; set; }
    [MaxLength(100)] public string? CutOwner { get; set; }
    [MaxLength(1000)] public string? Fab { get; set; }
    [MaxLength(1000)] public string? SewingTrims { get; set; }
    [MaxLength(1000)] public string? Zip { get; set; }
    [MaxLength(1000)] public string? Thread { get; set; }
    [MaxLength(1000)] public string? PackingTrims { get; set; }
    [MaxLength(500)] public string? Note { get; set; }

    /// <summary>The second box beside each material column (reference and ETA text).</summary>
    [MaxLength(1000)] public string? FabEta { get; set; }
    [MaxLength(1000)] public string? SewingEta { get; set; }
    [MaxLength(1000)] public string? ZipEta { get; set; }
    [MaxLength(1000)] public string? ThreadEta { get; set; }
    [MaxLength(1000)] public string? PackingEta { get; set; }
    [MaxLength(200)] public string? BlComments { get; set; }
    [MaxLength(60)] public string? Backlog { get; set; }
    [MaxLength(60)] public string? StoresFab { get; set; }
    [MaxLength(60)] public string? StoresAcc { get; set; }
    [MaxLength(60)] public string? FixedEtd { get; set; }
    [MaxLength(60)] public string? Pp { get; set; }
    [MaxLength(60)] public string? SizeSet { get; set; }
    [MaxLength(60)] public string? PpMeeting { get; set; }
    /// <summary>"ACT ETD" typed over the sheet's formula; worked out from the output date when empty.</summary>
    public DateOnly? ActEtd { get; set; }
    /// <summary>The sheet's own "Status" column: WIP, Cut, Complete.</summary>
    [MaxLength(60)] public string? SheetStatus { get; set; }
    /// <summary>Column AX of the sheet, which has no heading there.</summary>
    [MaxLength(500)] public string? Ax { get; set; }
    [MaxLength(500)] public string? Button { get; set; }

    /// <summary>Values of the columns the planners added themselves: JSON of column id → text.</summary>
    public string? Extra { get; set; }

    public Dictionary<string, string> ExtraValues()
    {
        if (string.IsNullOrEmpty(Extra)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(Extra) ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    /// <summary>Changes only the columns given (a removed column keeps its values).</summary>
    public void SetExtra(IReadOnlyDictionary<string, string?> typed, IEnumerable<Guid> columns)
    {
        var values = ExtraValues();
        var changed = false;
        foreach (var id in columns.Select(c => c.ToString()))
        {
            if (!typed.TryGetValue(id, out var text)) continue;
            text = text?.Trim();
            if (text?.Length > 500) text = text[..500];
            if (string.IsNullOrEmpty(text)) changed |= values.Remove(id);
            else if (!values.TryGetValue(id, out var had) || had != text) { values[id] = text; changed = true; }
        }
        if (changed) Extra = values.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(values);
    }

    /// <summary>
    /// Where the planners' sheet starts this order when it does not follow the order above it on the plan (the output date its
    /// Output formula adds to: the sheet's first order, or one after finished orders or a jump). Empty: it follows the order above.
    /// </summary>
    public DateTime? StartAt { get; set; }

    /// <summary>The row colour of the sheet, a key of <see cref="PlanTags.All"/>.</summary>
    [MaxLength(20)] public string? Tag { get; set; }

    /// <summary>Fully sewn, or coloured "Complete orders" as in the sheet.</summary>
    [NotMapped] public bool Completed => Tag == PlanTags.Complete || (Qty > 0 && OutputQty >= Qty);
    [NotMapped] public int ToSew => Math.Max(0, Qty - OutputQty);
    /// <summary>An empty fabric box, or any material box with something other than "OK", is still waiting.</summary>
    [NotMapped] public bool MaterialPending => string.IsNullOrWhiteSpace(Fab)
        || new[] { Fab, SewingTrims, Zip, Thread, PackingTrims }.Any(m => !string.IsNullOrWhiteSpace(m) && !m.Trim().StartsWith("ok", StringComparison.OrdinalIgnoreCase));
}

/// <summary>The size split of one MIE PO, from the buyer's "per SKU" file (Order_no, Size, Qty). Shown in the cutting preparation plan.</summary>
public class PoSize : Entity
{
    [MaxLength(40)] public string MiePo { get; set; } = "";
    /// <summary>JSON of size → pieces.</summary>
    public string Sizes { get; set; } = "{}";

    public Dictionary<string, int> Values()
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(Sizes) ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }
}

/// <summary>Pieces added to an order's cut, sent, received or fed totals by one save: the daily achievement.</summary>
public class CutHistory : Entity
{
    public Guid LineId { get; set; }
    public Guid RowId { get; set; }
    public DateOnly Date { get; set; }
    public int Cut { get; set; }
    public int Sent { get; set; }
    public int Received { get; set; }
    public int Fed { get; set; }
}

public class PlanHoliday : Entity
{
    /// <summary>Factory closed (moves the plan by a day) or only marked on the calendar.</summary>
    public bool Closed { get; set; } = true;
    /// <summary>SL: what the planners' Excel dates already allow for on this day; empty = an ordinary day (only Sunday closed).</summary>
    public bool? SheetClosed { get; set; }
    public OrderBookRegion Region { get; set; }
    public DateOnly Date { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
}

/// <summary>A year of the working calendar that was locked or opened by hand.</summary>
public class PlanCalendarYear : Entity
{
    public OrderBookRegion Region { get; set; }
    public int Year { get; set; }
    public bool Locked { get; set; }

    /// <summary>A year with no row of its own is locked once it is over.</summary>
    public static bool IsLocked(IEnumerable<PlanCalendarYear> set, int year, DateOnly today) => set.FirstOrDefault(y => y.Year == year)?.Locked ?? year < today.Year;
}

/// <summary>The colour key at the top of the planners' sheets.</summary>
public static class PlanTags
{
    public const string Complete = "Complete";
    public static readonly (string Key, string Label, string Colour)[] All =
    {
        (Complete, "Complete orders", "#808080"), ("Wip", "WIP", "#c0c0c0"), ("Fabric", "Fabric & Acc pending", "#92d050"), ("Changer", "Changers", "#00b0f0"),
        ("Prio", "Prio Order", "#ff0000"), ("New", "New Order", "#ffff00"), ("Fixed", "Fixed Orders", "#00b050"),
    };
    public static string? Valid(string? key) => All.Any(t => t.Key == key) ? key : null;
    public static string? Colour(string? key) => All.FirstOrDefault(t => t.Key == key).Colour;
}

/// <summary>The line plan boxes that have their own list in the Order Book Master.</summary>
public static class PlanMasters
{
    public static readonly (ObMasterKind Kind, string Label, bool Material, Func<PlanRow, string?> Value)[] All =
    {
        (ObMasterKind.Cust, "Cust", false, r => r.Cust), (ObMasterKind.Prio, "Prio", false, r => r.Prio), (ObMasterKind.Ct, "CT", false, r => r.Ct),
        (ObMasterKind.Specification, "Specification", false, r => r.Specification), (ObMasterKind.Color, "Color", false, r => r.Color), (ObMasterKind.FabricQul, "Fabric Qul", false, r => r.FabricQul),
        (ObMasterKind.Fab, "Fab", true, r => r.Fab), (ObMasterKind.SewingTrims, "Sewing Trims", true, r => r.SewingTrims), (ObMasterKind.Zip, "Zip", true, r => r.Zip),
        (ObMasterKind.Thread, "Thread", true, r => r.Thread), (ObMasterKind.PackingTrims, "Packing Trims", true, r => r.PackingTrims),
    };

    /// <summary>What a typed box puts in the master. A material box lists its R numbers (the ETA text stays on the order).</summary>
    public static IEnumerable<string> Values(bool material, string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
        if (!material) return text.Length <= 80 ? new[] { text } : Array.Empty<string>();
        var codes = System.Text.RegularExpressions.Regex.Matches(text, @"\bR\d{6,}\b").Select(m => m.Value).Distinct().ToArray();
        return codes.Length > 0 ? codes : text.Length <= 20 ? new[] { text } : Array.Empty<string>();
    }
}

/// <summary>Where a column added by the planners sits: "before:Model" or "after:Fab", kept in the master row's Place.</summary>
public static class PlanColumns
{
    /// <summary>The headings of the plan screen, left to right.</summary>
    public static readonly string[] Headings =
    {
        "Colour", "Line", "CT", "Cust", "Prio", "Specification", "MIE PO", "D365 PO", "Model", "Description", "Fabric Qul", "Color", "Sw mn", "RE-W", "ETD", "week", "Date", "Confirmed", "EXW", "ACT ETD",
        "Qnty", "Tot mn", "Planned Effi %", "Eff%", "Marker ready date", "Cut", "Input", "Output", "Days", "Stock", "Fab", "Fab ETA", "Sewing Trims", "Sewing ETA", "Zip", "Zip ETA", "Thread", "Thread ETA",
        "Packing Trims", "Packing ETA", "Holidays", "Note", "BL Comments", "cut", "input", "output", "balance", "to be produced", "Backlog", "Status", "Stores Fab", "Acc", "AX", "Button", "Fixed ETD", "PP", "Size Set", "PP Meeting",
    };

    /// <summary>The MM (International) screen and download use the planners' MM workbook headings, as each factory's sheet spells them.</summary>
    public static string Label(string heading, bool mm, string? factory)
    {
        if (!mm) return heading == "ETD" ? "REQ ETD" : heading;
        var guston = factory != null && factory.StartsWith("Guston", StringComparison.OrdinalIgnoreCase);
        return heading switch
        {
            "Fabric Qul" => "Fabric-Qul",
            "Sw mn" => guston ? "smv" : "S-mn",
            "RE-W" => guston ? "RE-W" : "REQ EX",
            "ETD" => "REQ ETD",
            "week" => "FTY EXW",
            "Date" => "FTY EXD",
            "EXW" => guston ? "ACT EXW" : "ACT EX",
            "ACT ETD" => "ACT Cargo handover date",
            "Confirmed" => "DEL Confirm",
            "Qnty" => "Qnty-+%",
            "Tot mn" => "Tot-mn",
            "Marker ready date" => guston ? "Marker Ready Date" : "Marker ready date",
            "Sewing Trims" => "Sewing Trim",
            "Packing Trims" => "Packing Trim",
            "cut" => "Cut",
            "input" => "Input",
            "output" => "Output",
            "balance" => "Balance",
            "to be produced" => "-mn",
            "Size Set" => "SIZE SET",
            "PP Meeting" => "PP MEETING",
            _ => heading,
        };
    }

    /// <summary>MM cargo handover date as the sheet: a typed date, else Stock + 7 (the line's EXW days less its stock days).</summary>
    public static DateOnly? Cargo(PlanLine line, PlanRow r, PlanDates? d) =>
        r.ActEtd ?? (d == null || d.Stock == default ? null : d.Stock.AddDays(line.ExFactoryAfter - line.StockAfter));

    public const int EtdAfterStock = 7;

    /// <summary>
    /// SL "ACT ETD": always the Stock (in stock) date + 7; the sheet's own date is not shown. "REQ ETD" is the buyer's date and
    /// is shown as typed. MM: the cargo date.
    /// </summary>
    public static DateOnly? ActEtd(PlanLine line, PlanRow r, PlanDates? d) =>
        line.Region != OrderBookRegion.SL ? Cargo(line, r, d) : d == null || d.Stock == default ? null : d.Stock.AddDays(EtdAfterStock);

    /// <summary>The ETD shown outside the plan's own REQ ETD column: SL shows ACT ETD, MM its requested date. Late is still judged on the requested date.</summary>
    public static DateOnly? ShownEtd(PlanLine line, PlanRow r, PlanDates? d) => line.Region == OrderBookRegion.SL ? ActEtd(line, r, d) : r.Etd;
    public static string EtdName(OrderBookRegion region) => region == OrderBookRegion.SL ? "ACT ETD" : "ETD";
    public static string LateName(OrderBookRegion region) => region == OrderBookRegion.SL ? "REQ ETD" : "ETD";

    public static (bool Before, string Anchor) Parse(string? place)
    {
        var parts = (place ?? "").Split(':', 2);
        return parts.Length == 2 && parts[1].Length > 0 ? (parts[0] == "before", parts[1]) : (false, "");
    }

    /// <summary>The index in <paramref name="heads"/> where the column goes; the end when no position is chosen.</summary>
    public static int IndexIn(IList<string> heads, string? place)
    {
        var (before, anchor) = Parse(place);
        if (anchor.Length == 0) return heads.Count;
        var i = heads.IndexOf(anchor);
        if (i >= 0) return before ? i : i + 1;
        // the sheet being written has no such heading: stay after the nearest heading to its left
        for (var k = Array.IndexOf(Headings, anchor) - 1; k >= 0; k--)
            if (heads.IndexOf(Headings[k]) is var j and >= 0) return j + 1;
        return heads.Count;
    }
}

/// <summary>The calculated columns of one row.</summary>
public record PlanDates(decimal Days, DateOnly MarkerReady, DateOnly Cut, DateOnly Input, DateOnly Output, DateOnly Stock, bool Late, IReadOnlyList<DateOnly>? ClosedDays = null);

/// <summary>
/// The sheet's formulas, exactly as the planners' workbook: days = Qnty × SMV ÷ efficiency ÷ minutes ÷ (operators × attendance) (plus any extra days);
/// output = previous output + days × spread; input = previous output − 2; cut = input − 7; marker ready = cut − 7; stock = output + 4.
/// The day numbers shown are the defaults; each line has its own.
/// A line that follows the sheet (its orders carry the sheet's start dates, <see cref="PlanRow.StartAt"/>) chains like the sheet: from the
/// sheet's start, through finished orders too, and without the calendar (the sheet puts holidays in the days as +1).
/// Any other line starts today (or when it is free) and moves by the factory calendar.
/// </summary>
public static class LinePlanner
{
    public static Dictionary<Guid, PlanDates> Schedule(PlanLine line, IEnumerable<PlanRow> openRows, IReadOnlyCollection<PlanHoliday> calendar, DateOnly today)
    {
        var result = new Dictionary<Guid, PlanDates>();
        var wanted = openRows.ToList();
        var asked = wanted.Select(r => r.Id).ToHashSet();
        var sheet = wanted.Any(r => r.StartAt != null) || line.Rows.Any(r => r.StartAt != null);
        // the sheet keeps finished orders in its chain, so they still take their days
        var chain = sheet ? wanted.Concat(line.Rows.Where(r => r.Completed && !asked.Contains(r.Id))).OrderBy(r => r.Seq).ToList() : wanted.OrderBy(r => r.Seq).ToList();
        var start = line.FreeFrom is { } f && f > today ? f : today;
        var at = start.ToDateTime(TimeOnly.MinValue);
        // the days that move the plan, each counted once: a weekday or Saturday factory closed adds a day, a Sunday factory open
        // takes one away. A closed Sunday is the normal day off, already covered by the day spread.
        var marked = sheet ? new List<PlanHoliday>() : calendar.Where(h => h.Date >= start && h.Closed != (h.Date.DayOfWeek == DayOfWeek.Sunday)).OrderBy(h => h.Date).ToList();
        var next = 0;
        var saved = 0; // extra days worked that no order has used yet
        // SL dates copied from Excel move by the days changed in the calendar since: closed = a day later, opened = a day earlier
        var changes = calendar.Where(h => h.Closed != (h.SheetClosed ?? h.Date.DayOfWeek == DayOfWeek.Sunday)).OrderBy(h => h.Date).ToList();
        DateOnly Moved(DateOnly date)
        {
            foreach (var h in changes)
                if (h.Closed ? date >= h.Date : date > h.Date) date = date.AddDays(h.Closed ? 1 : -1);
            return date;
        }
        foreach (var r in chain)
        {
            if (r.StartAt is { } from) at = from;
            var eff = r.Eff is > 0 ? r.Eff.Value : line.Efficiency;
            var operators = r.Operators is > 0 ? r.Operators.Value : line.Operators;
            var minutes = r.Minutes is > 0 ? r.Minutes.Value : line.Minutes;
            var capacity = minutes * operators * line.Attendance * eff;
            // as the sheet: the whole quantity (Tot mn = Qnty × SMV), not only the pieces still to sew
            var days = (capacity > 0 ? r.Qty * r.Smv / capacity : 0) + r.ExtraDays;
            var end = at.AddDays((double)(days * line.Spread));
            // SL mirrors the planners' Excel: its own dates are shown, and an order added in the app follows them
            if (line.Region == OrderBookRegion.SL && r.SheetOutput is { } sheetOutput)
            {
                // a finished order keeps the dates it was made on
                DateOnly Now(DateOnly date) => r.Completed ? date : Moved(date);
                var output0 = Now(sheetOutput);
                if (asked.Contains(r.Id))
                {
                    var from0 = r.SheetInput ?? sheetOutput;
                    var cut0 = r.SheetCut ?? from0.AddDays(-line.CutBefore);
                    var stock0 = Now(r.SheetStock ?? sheetOutput.AddDays(line.StockAfter));
                    var shut = r.Completed ? new List<DateOnly>() : changes.Where(h => h.Closed && h.Date >= from0 && h.Date <= output0).Select(h => h.Date).ToList();
                    result[r.Id] = new PlanDates(r.SheetDays ?? days, Now(r.SheetMarker ?? cut0.AddDays(-line.MarkerBefore)), Now(cut0), Now(from0), output0, stock0,
                        !r.Completed && r.Etd is { } due0 && stock0 > due0, shut);
                }
                at = output0.ToDateTime(TimeOnly.MinValue);
                continue;
            }
            var closed = new List<DateOnly>();
            while (next < marked.Count && marked[next].Date <= DateOnly.FromDateTime(end))
            {
                if (marked[next].Closed) { closed.Add(marked[next].Date); end = end.AddDays(1); }
                else saved++;
                next++;
            }
            // an order cannot finish before it starts: what is left over goes to the next one
            var use = Math.Min(saved, (int)Math.Floor((end - at).TotalDays));
            if (use > 0) { end = end.AddDays(-use); saved -= use; }
            var input = DateOnly.FromDateTime(at.AddDays(-line.InputBefore));
            var output = DateOnly.FromDateTime(end);
            var stock = output.AddDays(line.StockAfter);
            var cut = input.AddDays(-line.CutBefore);
            if (asked.Contains(r.Id))
                result[r.Id] = r.Completed && sheet
                    // a finished order shows the dates the sheet has for it, as they were (a date the sheet left empty stays empty)
                    ? new PlanDates(days, r.SheetMarker ?? default, r.SheetCut ?? default, r.SheetInput ?? default, r.SheetOutput ?? default, r.SheetStock ?? default, false, closed)
                    : new PlanDates(days, cut.AddDays(-line.MarkerBefore), cut, input, output, stock, r.Etd is { } etd && stock > etd, closed);
            at = end;
        }
        return result;
    }

    /// <summary>
    /// After the orders of a line changed place (sequence changed, an order moved away or removed): the sheet's start date of the
    /// line belongs to whichever order is now first, as the first row of the sheet keeps it. Other start dates (a jump in the sheet) stay.
    /// <paramref name="before"/> and <paramref name="after"/> are the line's rows in sewing order.
    /// </summary>
    public static void KeepLineStart(IList<PlanRow> before, IList<PlanRow> after)
    {
        var oldFirst = before.FirstOrDefault();
        var newFirst = after.FirstOrDefault();
        if (oldFirst?.StartAt == null || oldFirst == newFirst) return;
        if (newFirst != null && newFirst.StartAt == null) newFirst.StartAt = oldFirst.StartAt;
        oldFirst.StartAt = null;
    }

    public static int Week(DateOnly d) => CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(d.ToDateTime(TimeOnly.MinValue), CalendarWeekRule.FirstDay, DayOfWeek.Sunday);
}
