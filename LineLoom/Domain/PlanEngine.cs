namespace LineLoom.Domain;

// Pure planning engine (PL-R1 … PL-R4). No database or web types, so it is fast to test and can move to a
// separate planning service later. Ported from the prototype's engine/planning.ts and aligned with the spec.

public sealed record FactoryInfo(Guid Id, EfficiencyMode Mode, decimal DefaultEfficiency, bool[] WorkingWeekdays, decimal?[] ShiftHours);
public sealed record LineInfo(Guid Id, Guid FactoryId, int Operators, decimal Hours);
public sealed record DayOverride(decimal Hours, int Operators, bool IsWorkingDay);
public sealed record OplInfo(Guid Id, Guid OrderId, Guid ProductTypeId, DateOnly DeliveryDate, decimal Smv,
    decimal? EfficiencyOverride, decimal? OverridingFactor, Guid? LearningCurveId);
/// <param name="Frozen">Days already worked (history). They are never recomputed: changes take effect from tomorrow (PB-11).</param>
/// <param name="Seq">Position on the line before this change; keeps strips with the same start date in a stable order.</param>
/// <param name="Fresh">True for a strip just placed or moved: on a start-date tie it goes behind the strips already there.</param>
/// <param name="ResumeFrom">Earliest date the remaining quantity may be scheduled (tomorrow normally; today after recalibration).</param>
public sealed record PlanStrip(Guid Id, Guid OplId, Guid LineId, DateOnly StartDate, int Qty,
    decimal? EfficiencyOverride = null, decimal? OverridingFactor = null, Guid? LearningCurveId = null,
    IReadOnlyList<EngineDay>? Frozen = null, DateOnly? ResumeFrom = null, int Seq = int.MaxValue, bool Fresh = false);
public sealed record EngineDay(DateOnly Date, int Qty, decimal Eff, decimal AvailMin);
public sealed record ScheduledStrip(PlanStrip Strip, DateOnly Start, DateOnly End, List<EngineDay> Days);

public sealed class PlanContext
{
    public Dictionary<Guid, FactoryInfo> Factories { get; init; } = new();
    public Dictionary<Guid, LineInfo> Lines { get; init; } = new();
    public Dictionary<Guid, HashSet<DateOnly>> Holidays { get; init; } = new();                 // by factory
    public Dictionary<(Guid Line, DateOnly Date), DayOverride> Overrides { get; init; } = new(); // line_calendar rows
    public Dictionary<Guid, List<decimal>> Curves { get; init; } = new();                       // Day1..DayN efficiency %
    public Dictionary<(Guid Line, Guid Product), decimal> LineProductEff { get; init; } = new();
    public Dictionary<Guid, OplInfo> Opls { get; init; } = new();
}

public static class PlanEngine
{
    private const int Horizon = 730;

    /// <summary>Working day for the line: per-day override, else the factory's weekly pattern minus holidays.</summary>
    public static bool IsWorkingDay(PlanContext c, LineInfo line, DateOnly d)
    {
        if (c.Overrides.TryGetValue((line.Id, d), out var o)) return o.IsWorkingDay && o.Hours > 0 && o.Operators > 0;
        var f = c.Factories[line.FactoryId];
        if (!f.WorkingWeekdays[(int)d.DayOfWeek]) return false;
        return !(c.Holidays.TryGetValue(line.FactoryId, out var h) && h.Contains(d));
    }

    public static (int Operators, decimal Hours) DayCapacity(PlanContext c, LineInfo line, DateOnly d)
    {
        if (c.Overrides.TryGetValue((line.Id, d), out var o)) return (o.Operators, o.Hours);
        var f = c.Factories[line.FactoryId];
        return (line.Operators, f.ShiftHours[(int)d.DayOfWeek] ?? line.Hours);
    }

    /// <summary>PL-R1: AvailMin = operators × hours × 60 (0 on non-working days).</summary>
    public static decimal AvailableMinutes(PlanContext c, LineInfo line, DateOnly d)
    {
        if (!IsWorkingDay(c, line, d)) return 0;
        var (ops, hrs) = DayCapacity(c, line, d);
        return PlanningRules.AvailableMinutes(ops, hrs);
    }

    /// <summary>PL-R2: over-riding factor → order efficiency (strip, then OPL) → product line efficiency → factory default; then the learning curve.</summary>
    public static decimal EffectiveEfficiency(PlanContext c, PlanStrip s, int dayNo)
    {
        var opl = c.Opls[s.OplId]; var line = c.Lines[s.LineId]; var f = c.Factories[line.FactoryId];
        c.LineProductEff.TryGetValue((line.Id, opl.ProductTypeId), out var lpe);
        var baseEff = s.OverridingFactor ?? s.EfficiencyOverride ?? opl.OverridingFactor ?? opl.EfficiencyOverride
            ?? (c.LineProductEff.ContainsKey((line.Id, opl.ProductTypeId)) ? lpe : f.DefaultEfficiency);
        var lc = s.LearningCurveId ?? opl.LearningCurveId;
        if (lc is null || !c.Curves.TryGetValue(lc.Value, out var curve) || curve.Count == 0) return baseEff;
        return PlanningRules.ApplyLearningCurve(f.Mode, baseEff, curve[Math.Min(dayNo, curve.Count) - 1]);
    }

    /// <summary>PL-R1: fill consecutive working days from <paramref name="start"/> until the quantity is reached.
    /// Frozen (already-worked) days are kept as they are and the remaining quantity continues after them.</summary>
    public static ScheduledStrip Schedule(PlanContext c, PlanStrip s, DateOnly? start = null)
    {
        var line = c.Lines[s.LineId]; var opl = c.Opls[s.OplId];
        var days = new List<EngineDay>(); var left = s.Qty; var dayNo = 0; DateOnly d;
        if (s.Frozen is { Count: > 0 })
        {
            days.AddRange(s.Frozen); left = s.Qty - s.Frozen.Sum(x => x.Qty); dayNo = s.Frozen.Count;
            d = s.Frozen[^1].Date.AddDays(1);
            if (s.ResumeFrom is { } r && r > d) d = r;
        }
        else d = start ?? s.StartDate;
        var from = days.Count > 0 ? days[0].Date : d;
        for (var guard = 0; left > 0 && guard < Horizon; guard++, d = d.AddDays(1))
        {
            var avail = AvailableMinutes(c, line, d);
            if (avail <= 0) continue;
            dayNo++;
            var eff = EffectiveEfficiency(c, s, dayNo);
            var cap = Math.Max(1, (int)Math.Floor(avail * eff / 100m / opl.Smv));   // always make progress, even at tiny efficiency
            var q = Math.Min(cap, left);
            days.Add(new EngineDay(d, q, eff, avail));
            left -= q;
        }
        return new ScheduledStrip(s, days.Count > 0 ? days[0].Date : from, days.Count > 0 ? days[^1].Date : from, days);
    }

    public static DateOnly NextWorkingDay(PlanContext c, LineInfo line, DateOnly date)
    {
        var d = date.AddDays(1);
        for (var g = 0; !IsWorkingDay(c, line, d) && g < 60; g++) d = d.AddDays(1);
        return d;
    }

    /// <summary>Line order: by start date; on a tie the strip already there stays first (then its previous sequence, then id), so the result never depends on random ids.</summary>
    public static List<PlanStrip> Ordered(IEnumerable<PlanStrip> strips)
        => strips.OrderBy(s => s.StartDate).ThenBy(s => s.Fresh).ThenBy(s => s.Seq).ThenBy(s => s.Id).ToList();

    /// <summary>PL-R3: strips keep their start order; any strip that would overlap the previous one starts on the next working day after it.</summary>
    public static Dictionary<Guid, DateOnly> ReflowLine(PlanContext c, Guid lineId, IEnumerable<PlanStrip> strips)
    {
        var line = c.Lines[lineId];
        var onLine = Ordered(strips.Where(s => s.LineId == lineId));
        var result = new Dictionary<Guid, DateOnly>();
        DateOnly? prevEnd = null;
        foreach (var s in onLine)
        {
            var start = s.StartDate;
            if (s.Frozen is not { Count: > 0 } && prevEnd is { } pe && start <= pe) start = NextWorkingDay(c, line, pe);   // a strip already in production is never pushed
            result[s.Id] = start;
            prevEnd = Schedule(c, s with { StartDate = start }).End;
        }
        return result;
    }

    /// <summary>PL-R4: days the strip finishes after (delivery − buffer); 0 = on time.</summary>
    public static int Lateness(PlanContext c, ScheduledStrip s, int bufferDays)
        => PlanningRules.MissesDeliveryByDays(s.End, c.Opls[s.Strip.OplId].DeliveryDate, bufferDays);

    /// <summary>"Pull strips": close gaps so each strip starts right after the previous one ends.</summary>
    public static Dictionary<Guid, DateOnly> Pull(PlanContext c, Guid lineId, IEnumerable<PlanStrip> strips)
    {
        var onLine = Ordered(strips.Where(s => s.LineId == lineId));
        var res = new Dictionary<Guid, DateOnly>();
        if (onLine.Count == 0) return res;
        var cursor = onLine[0].StartDate;
        foreach (var s in onLine)
        {
            if (s.Frozen is { Count: > 0 }) { res[s.Id] = s.StartDate; cursor = Schedule(c, s).End.AddDays(1); continue; }
            res[s.Id] = cursor; cursor = Schedule(c, s with { StartDate = cursor }).End.AddDays(1);
        }
        return res;
    }

    public static DateOnly Monday(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>PL-R4 High Level Board: capacity at the factory's standard efficiency vs planned load (qty × SMV), per week.</summary>
    public static (decimal Capacity, decimal Load, decimal Utilisation) WeeklyLoad(PlanContext c, IEnumerable<ScheduledStrip> scheduled,
        Guid factoryId, DateOnly weekStart, IReadOnlyCollection<Guid>? lineIds = null)
        => RangeLoad(c, scheduled, factoryId, Monday(weekStart), 7, lineIds);

    /// <summary>Capacity (available minutes × the factory's default efficiency) vs planned load (qty × SMV) over any date range.</summary>
    public static (decimal Capacity, decimal Load, decimal Utilisation) RangeLoad(PlanContext c, IEnumerable<ScheduledStrip> scheduled,
        Guid factoryId, DateOnly from, int days, IReadOnlyCollection<Guid>? lineIds = null)
    {
        var to = from.AddDays(days - 1);
        var f = c.Factories[factoryId];
        var lines = c.Lines.Values.Where(l => l.FactoryId == factoryId && (lineIds is null || lineIds.Contains(l.Id))).ToList();
        decimal capacity = 0, load = 0;
        for (var i = 0; i < days; i++) foreach (var l in lines) capacity += AvailableMinutes(c, l, from.AddDays(i)) * f.DefaultEfficiency / 100m;
        var set = lines.Select(l => l.Id).ToHashSet();
        foreach (var s in scheduled.Where(s => set.Contains(s.Strip.LineId)))
        {
            var smv = c.Opls[s.Strip.OplId].Smv;
            foreach (var day in s.Days.Where(d => d.Date >= from && d.Date <= to)) load += day.Qty * smv;
        }
        return (Math.Round(capacity), Math.Round(load), PlanningRules.Utilisation(load, capacity));
    }

    /// <summary>High Level Board colour of a capacity block: under (&lt; 75%), uniform, over (by up to the threshold hours), high, or none (no capacity).</summary>
    public static string LoadClass(decimal capacity, decimal load, decimal overloadHours)
        => capacity <= 0 ? "none" : load > capacity ? ((load - capacity) / 60m <= overloadHours ? "over" : "high") : load / capacity >= 0.75m ? "uniform" : "under";
}
