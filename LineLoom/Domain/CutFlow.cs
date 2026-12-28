namespace LineLoom.Domain;

/// <summary>
/// Cutting → dispatch → receipt → line feeding, as the cutting schedule of the factories. The deadlines are working days
/// before the feed date; the quantities are totals per order, so a later stage also proves the earlier ones.
/// </summary>
public static class CutFlow
{
    public const int CutDaysBefore = 3, SendDaysBefore = 2, ReceiveDaysBefore = 1;

    /// <summary>Factories whose cutting is done at another factory: their bundles are dispatched and received.</summary>
    private static readonly Dictionary<string, string> CutElsewhere = new(StringComparer.OrdinalIgnoreCase) { ["Thalawa"] = "Thabuththegama" };

    /// <summary>The factory that cuts for this line's factory, or null when it cuts for itself. Set on the cut page; Thalawa is known from the start.</summary>
    public static string? CutAt(PlanLine line) => line.CutAt != null ? (string.IsNullOrWhiteSpace(line.CutAt) ? null : line.CutAt.Trim()) : CutElsewhere.GetValueOrDefault(line.Factory);

    public static DateOnly PreviousWorkDay(DateOnly date, IReadOnlyCollection<PlanHoliday> calendar) => WorkDaysBefore(date, 1, calendar);

    /// <summary>What has to be reported: a passed deadline, a wrong count, or fabric / marker not ready for cutting that is due.</summary>
    public static List<string> Problems(CutItem i, DateOnly today, DateOnly next)
    {
        var list = new List<string>();
        if (i.FeedLeft == 0) return list;
        if (i.CutLeft > 0 && i.CutBy <= next && !i.FabricOk) list.Add("Fabric not ready");
        if (i.CutLeft > 0 && i.CutBy <= next && !i.Row.MarkerReady) list.Add("Marker not ready");
        if (i.CutLate(today)) list.Add($"Cutting late, {i.CutLeft:N0} pcs");
        if (i.SendLate(today)) list.Add($"Dispatch late, {i.SendLeft:N0} pcs");
        if (i.ReceiveLate(today)) list.Add($"Receipt late, {i.ReceiveLeft:N0} pcs");
        if (i.FeedLate(today)) list.Add($"Feeding late, {i.FeedLeft:N0} pcs");
        if (i.WrongCount) list.Add("Check quantities");
        return list;
    }

    /// <summary>Sunday is off unless the calendar marks it open; any other day is off when marked closed.</summary>
    public static bool IsOff(DateOnly day, IReadOnlyCollection<PlanHoliday> calendar)
    {
        var mark = calendar.FirstOrDefault(h => h.Date == day);
        return day.DayOfWeek == DayOfWeek.Sunday ? mark == null || mark.Closed : mark is { Closed: true };
    }

    public static DateOnly WorkDaysBefore(DateOnly date, int days, IReadOnlyCollection<PlanHoliday> calendar)
    {
        for (var left = days; left > 0;) { date = date.AddDays(-1); if (!IsOff(date, calendar)) left--; }
        return date;
    }

    public static DateOnly NextWorkDay(DateOnly date, IReadOnlyCollection<PlanHoliday> calendar)
    {
        do date = date.AddDays(1); while (IsOff(date, calendar));
        return date;
    }

    /// <summary>Every order of the lines that is not finished, earliest feed date first. The feed date is the line plan's Input date unless one was fixed.</summary>
    /// <summary>XXS, XS, S, M, L, XL, XXL, XXXL, 4XL…, then any other sizes by their number or name.</summary>
    public static (int, int, string) SizeOrder(string size)
    {
        var at = Array.IndexOf(new[] { "XXXS", "XXS", "XS", "S", "M", "L", "XL", "XXL", "XXXL" }, size);
        if (at >= 0) return (0, at, size);
        var x = System.Text.RegularExpressions.Regex.Match(size, @"^(\d+)XL$");
        if (x.Success) return (0, 5 + int.Parse(x.Groups[1].Value), size);
        var digits = System.Text.RegularExpressions.Regex.Match(size, @"\d+").Value;
        return (1, int.TryParse(digits, out var n) ? n : int.MaxValue, size);
    }

    public static List<CutItem> Items(IEnumerable<PlanLine> lines, IReadOnlyCollection<PlanHoliday> calendar, DateOnly today)
    {
        var list = new List<CutItem>();
        foreach (var line in lines)
        {
            var open = line.Rows.Where(r => !r.Completed).ToList();
            var dates = LinePlanner.Schedule(line, open, calendar, today);
            var elsewhere = CutAt(line) != null;
            foreach (var r in open)
            {
                var d = dates[r.Id];
                var feed = r.FeedDate ?? d.Input;
                list.Add(new CutItem(line, r, d, feed, WorkDaysBefore(feed, CutDaysBefore, calendar), WorkDaysBefore(feed, SendDaysBefore, calendar),
                    WorkDaysBefore(feed, ReceiveDaysBefore, calendar), elsewhere));
            }
        }
        return list.OrderBy(i => i.Feed).ThenBy(i => i.Line.Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Row.Seq).ToList();
    }
}

public record CutItem(PlanLine Line, PlanRow Row, PlanDates Dates, DateOnly Feed, DateOnly CutBy, DateOnly SendBy, DateOnly ReceiveBy, bool Transfer)
{
    private int Left(params int[] done) => Math.Max(0, Row.Qty - done.Max());
    public int CutLeft => Left(Row.InputQty, Row.CutQty, Row.SentQty, Row.ReceivedQty);
    public int SendLeft => Left(Row.InputQty, Row.SentQty, Row.ReceivedQty);
    public int ReceiveLeft => Left(Row.InputQty, Row.ReceivedQty);
    public int FeedLeft => Left(Row.InputQty);
    public bool FabricOk => Row.FabricReady ?? Row.Fab?.Trim().StartsWith("ok", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>A quantity above the order, or a stage below a later one.</summary>
    public bool WrongCount
    {
        get
        {
            var sent = Transfer ? Row.SentQty : 0;
            var received = Transfer ? Row.ReceivedQty : 0;
            return Math.Max(Math.Max(Row.CutQty, Row.InputQty), Math.Max(sent, received)) > Row.Qty
                || (Row.CutQty > 0 && Row.CutQty < Math.Max(Row.InputQty, Math.Max(sent, received)))
                || (sent > 0 && sent < Math.Max(Row.InputQty, received))
                || (received > 0 && received < Row.InputQty);
        }
    }

    public bool CutLate(DateOnly today) => CutLeft > 0 && CutBy < today;
    public bool SendLate(DateOnly today) => Transfer && SendLeft > 0 && SendBy < today;
    public bool ReceiveLate(DateOnly today) => Transfer && ReceiveLeft > 0 && ReceiveBy < today;
    public bool FeedLate(DateOnly today) => FeedLeft > 0 && Feed < today;
    /// <summary>Days after the cut-by date: counted to the Cut complete date once it is entered, otherwise to today while pieces are still to cut.</summary>
    public int CutDelayDays(DateOnly today) => Row.CutDoneDate is { } done ? Math.Max(0, done.DayNumber - CutBy.DayNumber) : CutLate(today) ? today.DayNumber - CutBy.DayNumber : 0;
    public int SendDelayDays(DateOnly today) => SendLate(today) ? today.DayNumber - SendBy.DayNumber : 0;
    public int ReceiveDelayDays(DateOnly today) => ReceiveLate(today) ? today.DayNumber - ReceiveBy.DayNumber : 0;
    public bool CutCountMissing(DateOnly today) => CutBy <= today && FeedLeft > 0 && Row.CutQty == 0 && Row.SentQty == 0 && Row.ReceivedQty == 0 && Row.InputQty == 0;
    public bool Late(DateOnly today) => CutLate(today) || SendLate(today) || ReceiveLate(today) || FeedLate(today);

    /// <summary>The "Next action" of the schedule, in the same order of checks.</summary>
    public string NextAction(DateOnly today) =>
        WrongCount ? "Check quantities"
        : FeedLeft == 0 ? "Fed"
        : (Transfer ? ReceiveLeft : CutLeft) == 0 ? "Ready to feed"
        : Feed <= today ? "Check feed now"
        : Transfer && SendLeft == 0 ? "Confirm receipt"
        : Transfer && CutLeft == 0 ? "Dispatch bundles"
        : !FabricOk || !Row.MarkerReady ? "Check releases"
        : CutBy < today ? "Cut overdue"
        : "Cut pending";
}
