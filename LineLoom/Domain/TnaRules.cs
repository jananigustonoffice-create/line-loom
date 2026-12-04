namespace LineLoom.Domain;

/// <summary>Pure TnA rules (TN-R1): target dates, delay, loop detection, critical path.</summary>
public static class TnaRules
{
    /// <summary>A template step. A step can have several pre-requisites; it starts after the latest one finishes.</summary>
    public sealed record StepDef(Guid Id, int DurationDays, IReadOnlyList<Guid> Prereqs, bool Critical);

    /// <summary>Days from the anchor to the end of each step = the latest pre-requisite end + the step's own duration.</summary>
    private static Dictionary<Guid, int> EndDays(IReadOnlyCollection<StepDef> steps)
    {
        var byId = steps.ToDictionary(s => s.Id);
        var cache = new Dictionary<Guid, int>();
        var onPath = new HashSet<Guid>();
        int End(Guid id)
        {
            if (cache.TryGetValue(id, out var v)) return v;
            if (!onPath.Add(id)) return 0;   // loop: callers check FindLoop first; never recurse forever
            var s = byId[id];
            var start = s.Prereqs.Where(byId.ContainsKey).Select(End).DefaultIfEmpty(0).Max();
            onPath.Remove(id);
            return cache[id] = start + s.DurationDays;
        }
        foreach (var s in steps) End(s.Id);
        return cache;
    }

    /// <summary>TN-R1: target = anchor + the longest chain of pre-requisite durations, including the step's own duration. No pre-requisite = starts at the anchor.</summary>
    public static Dictionary<Guid, DateOnly> TargetDates(IReadOnlyCollection<StepDef> steps, DateOnly anchor)
        => EndDays(steps).ToDictionary(kv => kv.Key, kv => anchor.AddDays(kv.Value));

    /// <summary>Total template duration = the longest chain.</summary>
    public static int TotalDuration(IReadOnlyCollection<StepDef> steps)
        => steps.Count == 0 ? 0 : EndDays(steps).Values.Max();

    /// <summary>Returns the ids forming a pre-requisite loop (empty list when none). TC-050.</summary>
    public static List<Guid> FindLoop(IReadOnlyCollection<StepDef> steps)
    {
        var byId = steps.ToDictionary(s => s.Id);
        var state = new Dictionary<Guid, int>();   // 1 = on the current path, 2 = finished
        var path = new List<Guid>();
        List<Guid>? Visit(Guid id)
        {
            if (state.GetValueOrDefault(id) == 2) return null;
            if (state.GetValueOrDefault(id) == 1) return path.Skip(path.IndexOf(id)).ToList();
            state[id] = 1; path.Add(id);
            foreach (var p in byId[id].Prereqs.Where(byId.ContainsKey))
                if (Visit(p) is { } loop) return loop;
            path.RemoveAt(path.Count - 1); state[id] = 2;
            return null;
        }
        foreach (var s in steps) if (Visit(s.Id) is { } loop) return loop;
        return new List<Guid>();
    }

    /// <summary>Critical path = the longest chain of dependent steps (ids from first to last): from the last-finishing step, follow the latest-finishing pre-requisite.</summary>
    public static List<Guid> CriticalPath(IReadOnlyCollection<StepDef> steps)
    {
        if (steps.Count == 0 || FindLoop(steps).Count > 0) return new List<Guid>();
        var byId = steps.ToDictionary(s => s.Id);
        var end = EndDays(steps);
        var path = new List<Guid>();
        Guid? cur = steps.OrderByDescending(s => end[s.Id]).First().Id;
        while (cur is { } id && !path.Contains(id))
        {
            path.Insert(0, id);
            var pre = byId[id].Prereqs.Where(byId.ContainsKey).ToList();
            cur = pre.Count == 0 ? null : pre.OrderByDescending(p => end[p]).First();
        }
        return path;
    }

    /// <summary>TN-R1: delay = completed (or today if open) − target, in days (negative = ahead).</summary>
    public static int DelayDays(DateOnly target, DateOnly? completed, DateOnly today)
        => (completed ?? today).DayNumber - target.DayNumber;

    public static string DelayBand(int delayDays, int slightMajorThreshold)
        => delayDays <= 0 ? "None" : delayDays <= slightMajorThreshold ? "Slight" : "Major";

    /// <summary>Overdue / Today / Upcoming bucket for open steps (US-050), evaluated in the factory's local date.</summary>
    public static string Bucket(DateOnly target, DateOnly today)
        => target < today ? "Overdue" : target == today ? "Today" : "Upcoming";

    /// <summary>TnA board / step marker category: ontime, late_done(_crit), late_open(_crit) or upcoming.</summary>
    public static string Category(StepStatus status, DateOnly target, DateOnly? completed, bool critical, DateOnly today)
        => status == StepStatus.Done
            ? ((completed ?? target) > target ? (critical ? "late_done_crit" : "late_done") : "ontime")
            : target < today ? (critical ? "late_open_crit" : "late_open") : "upcoming";

    /// <summary>Label and colour of each <see cref="Category"/>; critical ones get a dark-red ring.</summary>
    public static readonly IReadOnlyList<(string Key, string Label, string Color, bool Crit)> Categories = new[]
    {
        ("ontime", "Completed on time", "#22c55e", false),
        ("late_done", "Late but completed", "#eab308", false),
        ("late_done_crit", "Late but completed - critical", "#eab308", true),
        ("late_open", "Late but not completed", "#ef4444", false),
        ("late_open_crit", "Late but not completed - critical", "#ef4444", true),
        ("upcoming", "Upcoming", "#a1a1aa", false),
    };

    /// <summary>How a pre-requisite reads in the step panel.</summary>
    public static string PrereqStatus(StepStatus status, DateOnly target, DateOnly? completed, DateOnly today)
        => status == StepStatus.Done ? ((completed ?? target) > target ? "late but completed" : "completed")
            : target < today ? "late, not completed" : status == StepStatus.InProgress ? "in progress" : "not started";

    /// <summary>Stage label as the screens show it ("Pre Production").</summary>
    public static string StageLabel(TnaStage s) => s switch
    {
        TnaStage.OrderBooking => "Order Booking", TnaStage.PreProduction => "Pre Production",
        TnaStage.Production => "Production", TnaStage.PostProduction => "Post Production", _ => s.ToString(),
    };
}
