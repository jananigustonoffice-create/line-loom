using LineLoom.Domain;
using Xunit;

namespace LineLoom.Tests;

public class PlanEngineTests
{
    private static readonly Guid F = Guid.NewGuid(), L1 = Guid.NewGuid(), L2 = Guid.NewGuid(), P = Guid.NewGuid(), O = Guid.NewGuid(), Pt = Guid.NewGuid();

    private static PlanContext Ctx(EfficiencyMode mode = EfficiencyMode.Multiplicative, decimal defaultEff = 60, DateOnly? delivery = null,
        decimal? lineEff = null, decimal? oplEff = null, Dictionary<Guid, List<decimal>>? curves = null, params DateOnly[] holidays)
    {
        var c = new PlanContext
        {
            Factories = { [F] = new FactoryInfo(F, mode, defaultEff, new[] { false, true, true, true, true, true, true }, new decimal?[7]) },   // Mon–Sat working
            Lines = { [L1] = new LineInfo(L1, F, 24, 10), [L2] = new LineInfo(L2, F, 24, 10) },
            Opls = { [P] = new OplInfo(P, O, Pt, delivery ?? new DateOnly(2026, 12, 20), 8.4m, oplEff, null, null) },
        };
        c.Holidays[F] = holidays.ToHashSet();
        if (lineEff != null) { c.LineProductEff[(L1, Pt)] = lineEff.Value; c.LineProductEff[(L2, Pt)] = lineEff.Value; }
        if (curves != null) foreach (var kv in curves) c.Curves[kv.Key] = kv.Value;
        return c;
    }
    private static PlanStrip S(Guid line, string start, int qty, Guid? id = null, decimal? over = null, Guid? lc = null)
        => new(id ?? Guid.NewGuid(), P, line, DateOnly.Parse(start), qty, null, over, lc);

    [Fact] // TC-011: Saturday works, Sunday and the Monday holiday get no pieces
    public void TC011_HolidaysAndSundaysGetNoPieces()
    {
        var c = Ctx(lineEff: 90, holidays: new DateOnly(2026, 12, 7));
        var s = PlanEngine.Schedule(c, S(L1, "2026-12-05", 2000));   // Sat 5, Sun 6, Mon 7 (holiday), Tue 8
        Assert.Equal(new[] { new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 8) }, s.Days.Select(d => d.Date).ToArray());
        Assert.Equal(1542, s.Days[0].Qty);
        Assert.Equal(2000, s.Days.Sum(d => d.Qty));
    }

    [Fact] // TC-012: strip override beats order efficiency beats line efficiency beats factory default
    public void TC012_EfficiencyPriority()
    {
        var c = Ctx(lineEff: 60, oplEff: 70);
        Assert.Equal(80m, PlanEngine.EffectiveEfficiency(c, S(L1, "2026-12-01", 1, over: 80), 1));
        Assert.Equal(70m, PlanEngine.EffectiveEfficiency(c, S(L1, "2026-12-01", 1), 1));
        Assert.Equal(60m, PlanEngine.EffectiveEfficiency(Ctx(lineEff: 60), S(L1, "2026-12-01", 1), 1));
        Assert.Equal(55m, PlanEngine.EffectiveEfficiency(Ctx(defaultEff: 55), S(L1, "2026-12-01", 1), 1));
    }

    [Fact] // TC-013 / TC-014
    public void TC013_014_LearningCurveModes()
    {
        var lc = Guid.NewGuid(); var curves = new Dictionary<Guid, List<decimal>> { [lc] = new() { 50, 60, 65, 68, 70 } };
        var m = Ctx(EfficiencyMode.Multiplicative, lineEff: 60, curves: curves);
        Assert.Equal(30m, PlanEngine.EffectiveEfficiency(m, S(L1, "2026-12-01", 1, lc: lc), 1));
        var a = Ctx(EfficiencyMode.Absolute, lineEff: 60, curves: curves);
        Assert.Equal(50m, PlanEngine.EffectiveEfficiency(a, S(L1, "2026-12-01", 1, lc: lc), 1));
        Assert.Equal(60m, PlanEngine.EffectiveEfficiency(a, S(L1, "2026-12-01", 1, lc: lc), 5));   // capped at base
        Assert.Equal(60m, PlanEngine.EffectiveEfficiency(a, S(L1, "2026-12-01", 1, lc: lc), 40));  // beyond the curve uses its last day
    }

    [Fact] // TC-020: re-flow keeps strips from overlapping
    public void TC020_ReflowNeverOverlaps()
    {
        var c = Ctx(lineEff: 90);
        var a = S(L1, "2026-12-01", 5000); var b = S(L1, "2026-12-02", 3000);
        var starts = PlanEngine.ReflowLine(c, L1, new[] { a, b });
        var aEnd = PlanEngine.Schedule(c, a with { StartDate = starts[a.Id] }).End;
        Assert.True(starts[b.Id] > aEnd);
        Assert.Equal(PlanEngine.NextWorkingDay(c, c.Lines[L1], aEnd), starts[b.Id]);
    }

    [Fact]
    public void Reflow_LeavesNonOverlappingStripsAlone()
    {
        var c = Ctx(lineEff: 90);
        var a = S(L1, "2026-12-01", 1000); var b = S(L1, "2026-12-14", 1000);
        var starts = PlanEngine.ReflowLine(c, L1, new[] { a, b });
        Assert.Equal(DateOnly.Parse("2026-12-01"), starts[a.Id]);
        Assert.Equal(DateOnly.Parse("2026-12-14"), starts[b.Id]);
    }

    [Fact] // TC-021: counts days past (delivery − buffer)
    public void TC021_DeliveryLateness()
    {
        var c = Ctx(lineEff: 90, delivery: new DateOnly(2026, 12, 3));
        var s = PlanEngine.Schedule(c, S(L1, "2026-12-01", 6000));   // 4 working days → ends Fri 4
        Assert.Equal(DateOnly.Parse("2026-12-04"), s.End);
        Assert.Equal(3, PlanEngine.Lateness(c, s, 2));   // required end = 1st
        Assert.Equal(0, PlanEngine.Lateness(Ctx(lineEff: 90, delivery: new DateOnly(2026, 12, 30)), s, 2));
    }

    [Fact] // per-day override: reduced hours lengthen the strip; a zero-hour day is skipped
    public void CalendarOverrides_ChangeCapacity()
    {
        var c = Ctx(lineEff: 90);
        var normal = PlanEngine.Schedule(c, S(L1, "2026-12-01", 4000));
        c.Overrides[(L1, DateOnly.Parse("2026-12-01"))] = new DayOverride(5, 24, true);   // half-day
        c.Overrides[(L1, DateOnly.Parse("2026-12-02"))] = new DayOverride(0, 24, false);  // off
        var changed = PlanEngine.Schedule(c, S(L1, "2026-12-01", 4000));
        Assert.True(changed.End > normal.End);
        Assert.DoesNotContain(changed.Days, d => d.Date == DateOnly.Parse("2026-12-02"));
        Assert.Equal(771, changed.Days[0].Qty);   // floor(24×5×60×0.9/8.4)
    }

    [Fact] // PB-09: weekly shift hours from the factory pattern apply when there is no per-day override
    public void ShiftPattern_HoursApply()
    {
        var c = Ctx(lineEff: 90);
        c.Factories[F] = c.Factories[F] with { ShiftHours = new decimal?[] { null, 10, 10, 10, 10, 10, 5 } };   // Saturday half day
        var s = PlanEngine.Schedule(c, S(L1, "2026-12-05", 1000));   // Saturday
        Assert.Equal(771, s.Days[0].Qty);
    }

    [Fact]
    public void Pull_ClosesGaps()
    {
        var c = Ctx(lineEff: 90);
        var a = S(L1, "2026-12-01", 1500); var b = S(L1, "2026-12-20", 1500);
        var pulled = PlanEngine.Pull(c, L1, new[] { a, b });
        var aEnd = PlanEngine.Schedule(c, a with { StartDate = pulled[a.Id] }).End;
        Assert.Equal(aEnd.AddDays(1), pulled[b.Id]);
    }

    [Fact] // TC-030: weekly load vs capacity; a strip contributes qty × SMV only inside the week
    public void TC030_WeeklyLoadAndUtilisation()
    {
        var c = Ctx(defaultEff: 60, lineEff: 60);
        var week = DateOnly.Parse("2026-12-07");   // Monday
        // capacity: 2 lines × 6 working days × 24×10×60 min × 60% = 103,680
        var strip = PlanEngine.Schedule(c, S(L1, "2026-12-07", 20000));
        var r = PlanEngine.WeeklyLoad(c, new[] { strip }, F, week);
        Assert.Equal(172800m, r.Capacity / 0.6m);
        Assert.Equal(103680m, r.Capacity);
        Assert.True(r.Load > 0 && r.Load < 20000 * 8.4m);   // only this week's share of the strip
        Assert.Equal(PlanningRules.Utilisation(r.Load, r.Capacity), r.Utilisation);
        var line = PlanEngine.WeeklyLoad(c, new[] { strip }, F, week, new[] { L2 });
        Assert.Equal(0m, line.Load);   // the other line has nothing planned
    }

    [Fact]
    public void Monday_FindsWeekStart() => Assert.Equal(DateOnly.Parse("2026-12-07"), PlanEngine.Monday(DateOnly.Parse("2026-12-13")));

    [Fact]
    public void Schedule_AlwaysMakesProgressAtTinyEfficiency()
    {
        var c = Ctx(lineEff: 0.01m);
        var s = PlanEngine.Schedule(c, S(L1, "2026-12-01", 5));
        Assert.Equal(5, s.Days.Sum(d => d.Qty));
    }

    [Fact] // PB-11: an efficiency change takes effect from tomorrow; days already worked stay as history
    public void FrozenDays_AreKept_AndRemainderUsesNewEfficiency()
    {
        var c = Ctx(lineEff: 90);
        var strip = S(L1, "2026-12-01", 6000);
        var original = PlanEngine.Schedule(c, strip);                  // Tue 1, Wed 2, Thu 3, Fri 4 at 90%
        var frozen = original.Days.Where(d => d.Date <= DateOnly.Parse("2026-12-02")).ToList();   // "today" = Wed 2
        c.LineProductEff[(L1, Pt)] = 45;                                // efficiency halves
        var replanned = PlanEngine.Schedule(c, strip with { Frozen = frozen, ResumeFrom = DateOnly.Parse("2026-12-03") });
        Assert.Equal(frozen.Select(d => d.Qty), replanned.Days.Take(2).Select(d => d.Qty));   // history untouched
        Assert.Equal(6000, replanned.Days.Sum(d => d.Qty));
        Assert.True(replanned.End > original.End);                     // slower from tomorrow → ends later
        Assert.Equal(771, replanned.Days[2].Qty);                      // floor(14400 x 0.45 / 8.4)
    }

    [Fact]
    public void FrozenStrip_IsNotPushedByReflow_AndLearningCurveContinues()
    {
        var lc = Guid.NewGuid();
        var c = Ctx(lineEff: 60, curves: new() { [lc] = new() { 50, 100 } });
        var first = S(L1, "2026-12-01", 2000, lc: lc);
        var sched = PlanEngine.Schedule(c, first);
        var frozen = sched.Days.Take(1).ToList();
        var frozenStrip = first with { Frozen = frozen, ResumeFrom = DateOnly.Parse("2026-12-02") };
        var other = S(L1, "2026-12-01", 500);
        var starts = PlanEngine.ReflowLine(c, L1, new[] { frozenStrip, other });
        Assert.Equal(DateOnly.Parse("2026-12-01"), starts[first.Id]);   // in production: stays put
        var cont = PlanEngine.Schedule(c, frozenStrip);
        Assert.Equal(30m, cont.Days[0].Eff);                            // day 1 = 60% x 50%
        Assert.Equal(60m, cont.Days[1].Eff);                            // day 2 continues the curve (x 100%)
    }

    [Fact] // a strip dropped on the same start date as an existing one goes behind it - whatever the random ids are
    public void Reflow_TieOnStartDate_ExistingStripStaysFirst()
    {
        var c = Ctx(lineEff: 90);
        for (var i = 0; i < 20; i++)   // many random id pairs: the outcome must never flip
        {
            var existing = S(L1, "2027-01-04", 3000, id: new Guid("ffffffff-0000-0000-0000-000000000000")) with { Seq = 1 };
            var dropped = S(L1, "2027-01-04", 2000, id: new Guid("00000000-0000-0000-0000-000000000001")) with { Fresh = true };
            var starts = PlanEngine.ReflowLine(c, L1, new[] { dropped, existing });
            Assert.Equal(DateOnly.Parse("2027-01-04"), starts[existing.Id]);
            Assert.True(starts[dropped.Id] > DateOnly.Parse("2027-01-04"));
        }
    }

    [Fact] // inserting BEFORE an existing strip pushes the later strip back
    public void Reflow_InsertBefore_PushesLaterStrip()
    {
        var c = Ctx(lineEff: 90);
        var later = S(L1, "2027-01-11", 3000) with { Seq = 1 };
        var inserted = S(L1, "2027-01-04", 9000) with { Fresh = true };   // 6 working days: ends Sat 9
        var starts = PlanEngine.ReflowLine(c, L1, new[] { later, inserted });
        Assert.Equal(DateOnly.Parse("2027-01-04"), starts[inserted.Id]);
        Assert.True(starts[later.Id] >= DateOnly.Parse("2027-01-11"));
    }
}
