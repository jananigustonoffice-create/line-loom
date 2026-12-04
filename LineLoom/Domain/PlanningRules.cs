namespace LineLoom.Domain;

/// <summary>Pure calculation rules from the spec (PL-R1, PL-R2, PL-R4). No database access, so they are unit-testable.</summary>
public static class PlanningRules
{
    /// <summary>PL-R1: AvailMin(d) = Operators(d) × Hours(d) × 60</summary>
    public static decimal AvailableMinutes(int operators, decimal hours) => operators * hours * 60m;

    /// <summary>PL-R1: Pieces(d) = floor(AvailMin × E ÷ SMV). Efficiency is a percentage (0–150).</summary>
    public static int PiecesPerDay(int operators, decimal hours, decimal efficiencyPct, decimal smv)
    {
        if (smv <= 0) throw new ArgumentOutOfRangeException(nameof(smv), "SMV must be greater than zero.");
        return (int)Math.Floor(AvailableMinutes(operators, hours) * (efficiencyPct / 100m) / smv);
    }

    /// <summary>
    /// PL-R2 base efficiency priority, highest first:
    /// over-riding factor (strip) → order efficiency (strip, then OTL) → product line efficiency → factory default.
    /// </summary>
    public static decimal BaseEfficiency(decimal? overridingFactor, decimal? orderEfficiencyStrip,
        decimal? orderEfficiencyOtl, decimal? productLineEfficiency, decimal factoryDefault)
        => overridingFactor ?? orderEfficiencyStrip ?? orderEfficiencyOtl ?? productLineEfficiency ?? factoryDefault;

    /// <summary>
    /// PL-R2 learning curve. Multiplicative: base × curve (60% × 50% = 30%).
    /// Absolute: the curve value replaces the base until the curve reaches it (capped at base).
    /// </summary>
    public static decimal ApplyLearningCurve(EfficiencyMode mode, decimal baseEfficiencyPct, decimal? curvePct)
    {
        if (curvePct is null) return baseEfficiencyPct;
        return mode == EfficiencyMode.Multiplicative
            ? baseEfficiencyPct * curvePct.Value / 100m
            : Math.Min(baseEfficiencyPct, curvePct.Value);
    }

    /// <summary>Curve value for a 1-based day number; days past the last defined day use the last value.</summary>
    public static decimal? CurveValue(IReadOnlyCollection<LearningCurveDay>? days, int dayNo)
    {
        if (days is null || days.Count == 0) return null;
        var ordered = days.OrderBy(d => d.DayNo).ToList();
        var exact = ordered.LastOrDefault(d => d.DayNo <= dayNo);
        return (exact ?? ordered[0]).EfficiencyPct;
    }

    /// <summary>PL-R4: required sewing end = delivery date − buffer days.</summary>
    public static DateOnly RequiredSewingEnd(DateOnly delivery, int bufferDays) => delivery.AddDays(-bufferDays);

    /// <summary>PL-R4: days a strip misses delivery by (0 when it makes it).</summary>
    public static int MissesDeliveryByDays(DateOnly stripEnd, DateOnly delivery, int bufferDays)
        => Math.Max(0, stripEnd.DayNumber - RequiredSewingEnd(delivery, bufferDays).DayNumber);

    /// <summary>PL-R4 utilisation = planned load minutes ÷ available minutes (as a percentage).</summary>
    public static decimal Utilisation(decimal loadMinutes, decimal availableMinutes)
        => availableMinutes <= 0 ? 0 : Math.Round(loadMinutes / availableMinutes * 100m, 1);

    /// <summary>PL-R4 order delivery status. Positive daysEarly = finishes before delivery.</summary>
    public static string DeliveryStatus(int daysEarly, int earlyOnTimeThreshold)
        => daysEarly > earlyOnTimeThreshold ? "Early" : daysEarly >= -earlyOnTimeThreshold ? "On time" : "Delayed";
}

public sealed record DayCapacity(DateOnly Date, int Operators, decimal Hours, bool IsWorking);

/// <summary>PL-R1 strip fill: consecutive working days until the quantity is reached; the last day may be partial.</summary>
public static class StripCalculator
{
    public sealed record StripDayResult(DateOnly Date, int Qty, decimal EfficiencyPct);

    public static List<StripDayResult> Fill(DateOnly start, int qty, decimal smv, EfficiencyMode mode,
        decimal baseEfficiencyPct, IReadOnlyCollection<LearningCurveDay>? curve,
        Func<DateOnly, DayCapacity> capacityFor, int maxDays = 1500)
    {
        var result = new List<StripDayResult>();
        var remaining = qty;
        var date = start;
        var dayNo = 0;
        for (var guard = 0; remaining > 0 && guard < maxDays; guard++, date = date.AddDays(1))
        {
            var cap = capacityFor(date);
            if (!cap.IsWorking || cap.Operators <= 0 || cap.Hours <= 0) continue;   // holiday / non-working day
            dayNo++;
            var eff = PlanningRules.ApplyLearningCurve(mode, baseEfficiencyPct, PlanningRules.CurveValue(curve, dayNo));
            var pieces = PlanningRules.PiecesPerDay(cap.Operators, cap.Hours, eff, smv);
            if (pieces <= 0) continue;
            var planned = Math.Min(pieces, remaining);
            result.Add(new StripDayResult(date, planned, Math.Round(eff, 2)));
            remaining -= planned;
        }
        if (remaining > 0) throw new InvalidOperationException("Strip cannot be completed: no capacity within the planning horizon.");
        return result;
    }
}
