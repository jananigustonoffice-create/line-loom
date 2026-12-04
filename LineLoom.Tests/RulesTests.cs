using LineLoom.Domain;
using Xunit;

namespace LineLoom.Tests;

/// <summary>Test cases taken from the specification's Test Plan (TC-xxx).</summary>
public class PlanningRulesTests
{
    [Fact] // TC-010: 24 operators, 10 h, SMV 8.4, efficiency 90% => 1,542 pieces/day
    public void TC010_DailyCapacity() => Assert.Equal(1542, PlanningRules.PiecesPerDay(24, 10, 90, 8.4m));

    [Fact] // TC-012: line 60%, order 70%, override 80% => 80%; remove override => 70%
    public void TC012_EfficiencyPriority()
    {
        Assert.Equal(80m, PlanningRules.BaseEfficiency(80, null, 70, 60, 50));
        Assert.Equal(70m, PlanningRules.BaseEfficiency(null, null, 70, 60, 50));
        Assert.Equal(60m, PlanningRules.BaseEfficiency(null, null, null, 60, 50));
        Assert.Equal(50m, PlanningRules.BaseEfficiency(null, null, null, null, 50));
        Assert.Equal(75m, PlanningRules.BaseEfficiency(null, 75, 70, 60, 50));   // strip-level order efficiency beats OTL-level
    }

    [Fact] // TC-013: Multiplicative, line 60%, curve Day1 50% => 30%
    public void TC013_LearningCurveMultiplicative() => Assert.Equal(30m, PlanningRules.ApplyLearningCurve(EfficiencyMode.Multiplicative, 60, 50));

    [Fact] // TC-014: Absolute, line 60%, Day1 50%, Day5 70% => Day1 50%, Day5 60% (capped at base)
    public void TC014_LearningCurveAbsolute()
    {
        Assert.Equal(50m, PlanningRules.ApplyLearningCurve(EfficiencyMode.Absolute, 60, 50));
        Assert.Equal(60m, PlanningRules.ApplyLearningCurve(EfficiencyMode.Absolute, 60, 70));
    }

    [Fact]
    public void CurveValue_UsesLastDefinedDayBeyondTheCurve()
    {
        var days = new List<LearningCurveDay> { new() { DayNo = 1, EfficiencyPct = 40 }, new() { DayNo = 2, EfficiencyPct = 55 }, new() { DayNo = 3, EfficiencyPct = 70 } };
        Assert.Equal(40m, PlanningRules.CurveValue(days, 1));
        Assert.Equal(55m, PlanningRules.CurveValue(days, 2));
        Assert.Equal(70m, PlanningRules.CurveValue(days, 9));
        Assert.Null(PlanningRules.CurveValue(null, 1));
    }

    [Fact] // TC-011: a strip across a holiday has no pieces on the holiday and ends one working day later
    public void TC011_StripSkipsHolidays()
    {
        var start = new DateOnly(2026, 12, 1);
        var holiday = new DateOnly(2026, 12, 2);
        DayCapacity Cap(DateOnly d) => new(d, 24, 10, d != holiday);
        var perDay = PlanningRules.PiecesPerDay(24, 10, 90, 8.4m);   // 1542
        var days = StripCalculator.Fill(start, perDay * 3, 8.4m, EfficiencyMode.Multiplicative, 90, null, Cap);
        Assert.Equal(3, days.Count);
        Assert.DoesNotContain(days, d => d.Date == holiday);
        Assert.Equal(new DateOnly(2026, 12, 4), days.Last().Date);   // 1st, 3rd, 4th
    }

    [Fact] // PL-R1: the last day may be partial and quantities always add up
    public void StripFill_LastDayPartialAndTotalsMatch()
    {
        DayCapacity Cap(DateOnly d) => new(d, 24, 10, true);
        var days = StripCalculator.Fill(new DateOnly(2026, 12, 1), 10000, 8.4m, EfficiencyMode.Multiplicative, 90, null, Cap);
        Assert.Equal(10000, days.Sum(d => d.Qty));
        Assert.True(days.Last().Qty < days.First().Qty);
    }

    [Fact]
    public void StripFill_AppliesLearningCurveByStripDayNumber()
    {
        var curve = new List<LearningCurveDay> { new() { DayNo = 1, EfficiencyPct = 50 }, new() { DayNo = 2, EfficiencyPct = 100 } };
        DayCapacity Cap(DateOnly d) => new(d, 10, 10, true);
        var days = StripCalculator.Fill(new DateOnly(2026, 12, 1), 5000, 10, EfficiencyMode.Multiplicative, 80, curve, Cap);
        Assert.Equal(40m, days[0].EfficiencyPct);   // 80% x 50%
        Assert.Equal(80m, days[1].EfficiencyPct);   // 80% x 100%
    }

    [Fact]
    public void StripFill_ThrowsWhenNoCapacityExists() =>
        Assert.Throws<InvalidOperationException>(() => StripCalculator.Fill(new DateOnly(2026, 12, 1), 100, 8, EfficiencyMode.Multiplicative, 60, null, d => new DayCapacity(d, 0, 0, false), 30));

    [Fact] // PL-R4: required sewing end = delivery - buffer; a strip ending after it misses delivery by N days
    public void TC021_MissesDelivery()
    {
        var delivery = new DateOnly(2027, 1, 20);
        Assert.Equal(new DateOnly(2027, 1, 13), PlanningRules.RequiredSewingEnd(delivery, 7));
        Assert.Equal(3, PlanningRules.MissesDeliveryByDays(new DateOnly(2027, 1, 16), delivery, 7));
        Assert.Equal(0, PlanningRules.MissesDeliveryByDays(new DateOnly(2027, 1, 10), delivery, 7));
    }

    [Fact] // TC-030: load 110% of capacity => 110%
    public void TC030_Utilisation() => Assert.Equal(110m, PlanningRules.Utilisation(11000, 10000));

    [Theory]
    [InlineData(5, 3, "Early")] [InlineData(2, 3, "On time")] [InlineData(-3, 3, "On time")] [InlineData(-4, 3, "Delayed")]
    public void DeliveryStatus(int daysEarly, int threshold, string expected) => Assert.Equal(expected, PlanningRules.DeliveryStatus(daysEarly, threshold));
}

public class TnaRulesTests
{
    private static Guid G(int n) => new(n, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    private static Guid[] P(params int[] n) => n.Select(G).ToArray();
    private static TnaRules.StepDef S(int id, int dur, params int[] pre) => new(G(id), dur, P(pre), false);

    [Fact] // TC-051 / TN-R1: target = anchor + cumulative durations; total = longest chain
    public void TC051_TargetDatesAreAnchorPlusCumulativeDurations()
    {
        var steps = new List<TnaRules.StepDef> { S(1, 10), S(2, 20, 1), S(3, 48, 2), S(4, 5, 1) };
        var anchor = new DateOnly(2026, 12, 1);
        var t = TnaRules.TargetDates(steps, anchor);
        Assert.Equal(anchor.AddDays(10), t[G(1)]);
        Assert.Equal(anchor.AddDays(30), t[G(2)]);
        Assert.Equal(anchor.AddDays(78), t[G(3)]);
        Assert.Equal(anchor.AddDays(15), t[G(4)]);
        Assert.Equal(78, TnaRules.TotalDuration(steps));
    }

    [Fact] // several pre-requisites: the step starts after the latest one finishes
    public void MultiplePrerequisites_StartAfterTheLatest()
    {
        var steps = new List<TnaRules.StepDef> { S(1, 10), S(2, 3), S(3, 4, 1, 2) };
        var t = TnaRules.TargetDates(steps, new DateOnly(2026, 12, 1));
        Assert.Equal(new DateOnly(2026, 12, 15), t[G(3)]);
        Assert.Equal(new[] { G(1), G(3) }, TnaRules.CriticalPath(steps));
        Assert.Equal(14, TnaRules.TotalDuration(steps));
    }

    [Fact] // TC-050: A requires B, B requires A => loop detected and named
    public void TC050_LoopDetected()
    {
        var steps = new List<TnaRules.StepDef> { S(1, 1, 2), S(2, 1, 1), S(3, 1) };
        var loop = TnaRules.FindLoop(steps);
        Assert.Equal(2, loop.Count);
        Assert.Contains(G(1), loop); Assert.Contains(G(2), loop);
        Assert.Empty(TnaRules.FindLoop(new List<TnaRules.StepDef> { S(1, 1), S(2, 1, 1) }));
        Assert.NotEmpty(TnaRules.FindLoop(new List<TnaRules.StepDef> { S(1, 1), S(2, 1, 1, 3), S(3, 1, 2) }));
    }

    [Fact]
    public void SelfReferenceIsALoop() => Assert.Single(TnaRules.FindLoop(new List<TnaRules.StepDef> { S(1, 1, 1) }));

    [Fact]
    public void CriticalPath_IsTheLongestChain()
    {
        var steps = new List<TnaRules.StepDef> { S(1, 10), S(2, 20, 1), S(3, 5, 1) };
        Assert.Equal(new[] { G(1), G(2) }, TnaRules.CriticalPath(steps));
    }

    [Fact] // TC-053: target 10-12, completed 14-12, threshold 3 => delay 4 days, major
    public void TC053_DelayAndBand()
    {
        var d = TnaRules.DelayDays(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 30));
        Assert.Equal(4, d);
        Assert.Equal("Major", TnaRules.DelayBand(d, 3));
        Assert.Equal("Slight", TnaRules.DelayBand(2, 3));
        Assert.Equal("None", TnaRules.DelayBand(-1, 3));
    }

    [Fact] // an open step's delay is measured to today
    public void OpenStepDelayUsesToday() => Assert.Equal(5, TnaRules.DelayDays(new DateOnly(2026, 12, 10), null, new DateOnly(2026, 12, 15)));

    [Fact] // TC-054: due yesterday / today / next week => Overdue / Today / Upcoming
    public void TC054_Buckets()
    {
        var today = new DateOnly(2026, 12, 10);
        Assert.Equal("Overdue", TnaRules.Bucket(today.AddDays(-1), today));
        Assert.Equal("Today", TnaRules.Bucket(today, today));
        Assert.Equal("Upcoming", TnaRules.Bucket(today.AddDays(7), today));
    }

    [Fact] // TnA board marker categories (prototype legend)
    public void TnaBoardCategories()
    {
        var today = new DateOnly(2026, 11, 26); var target = today.AddDays(-3);
        Assert.Equal("ontime", TnaRules.Category(StepStatus.Done, target, target, true, today));
        Assert.Equal("late_done", TnaRules.Category(StepStatus.Done, target, target.AddDays(1), false, today));
        Assert.Equal("late_done_crit", TnaRules.Category(StepStatus.Done, target, target.AddDays(1), true, today));
        Assert.Equal("late_open", TnaRules.Category(StepStatus.InProgress, target, null, false, today));
        Assert.Equal("late_open_crit", TnaRules.Category(StepStatus.NotStarted, target, null, true, today));
        Assert.Equal("upcoming", TnaRules.Category(StepStatus.NotStarted, today, null, true, today));
        Assert.Equal(6, TnaRules.Categories.Count);
    }

    [Fact] // step panel pre-requisite status text
    public void TnaPrereqStatus()
    {
        var today = new DateOnly(2026, 11, 26);
        Assert.Equal("completed", TnaRules.PrereqStatus(StepStatus.Done, today, today, today));
        Assert.Equal("late but completed", TnaRules.PrereqStatus(StepStatus.Done, today.AddDays(-2), today, today));
        Assert.Equal("late, not completed", TnaRules.PrereqStatus(StepStatus.InProgress, today.AddDays(-1), null, today));
        Assert.Equal("in progress", TnaRules.PrereqStatus(StepStatus.InProgress, today, null, today));
        Assert.Equal("not started", TnaRules.PrereqStatus(StepStatus.NotStarted, today.AddDays(2), null, today));
    }
}
