using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

public static class Clock
{
    /// <summary>"Today" in the account's default time zone (G-11).</summary>
    public static DateOnly Today
    {
        get
        {
            try { return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Sri Lanka Standard Time"))); }
            catch { return DateOnly.FromDateTime(DateTime.Today); }
        }
    }
}

/// <summary>An error the API turns into 404 / 409 / 422 with { code, message, details }.</summary>
public class PlanException : Exception
{
    public int Status { get; }
    public string Code { get; }
    public PlanException(int status, string code, string message) : base(message) { Status = status; Code = code; }
    public static PlanException NotFound(string what) => new(404, "NOT_FOUND", $"{what} not found.");
    public static PlanException Rule(string message) => new(422, "RULE_BROKEN", message);
    public static PlanException Conflict() => new(409, "PLAN_CHANGED", "The plan changed since you loaded it. Refresh the board and try again.");
}

public record PlanWarning(string Code, int Days, Guid? StripId, string? OrderKey);
public record PlanOutcome(Dictionary<Guid, int> LineVersions, List<PlanWarning> Warnings, string Message);
public record PreviewResult(DateOnly Start, DateOnly End, int Days, int LateByDays, int Qty);

/// <summary>
/// Database-backed planning (PB-05…PB-12). Every plan-changing action: loads the lines it touches, checks the
/// line versions the client read (409 on mismatch), mutates strips, re-flows and re-schedules the lines with the
/// pure <see cref="PlanEngine"/>, rewrites strip_day rows, bumps line versions, updates TnA date-from-plan and
/// writes the audit row — all in one transaction.
/// </summary>
public partial class PlanningService
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    private readonly TnaService _tna;
    private readonly ICurrentUser _user;
    public PlanningService(LineLoomDbContext db, AuditService audit, TnaService tna, ICurrentUser user) { _db = db; _audit = audit; _tna = tna; _user = user; }

    private sealed class Work
    {
        public List<Line> Lines { get; init; } = new();
        public List<Strip> Strips { get; init; } = new();
        public Dictionary<Guid, Opl> Opls { get; init; } = new();
        public Dictionary<Guid, OrderHeader> Orders { get; init; } = new();
        public HashSet<Guid> Moved { get; } = new();          // strips whose start was changed on purpose: no frozen history
        public HashSet<Guid> TouchedOrders { get; } = new();
        public List<PlanWarning> Warnings { get; } = new();
        public DateOnly? ResumeFrom { get; set; }
        public Func<Strip, IReadOnlyList<EngineDay>?>? FrozenOverride { get; set; }
        public int Buffer { get; set; }
    }

    // ---------------------------------------------------------------- scope
    private async Task<List<Guid>> AllowedFactoryIdsAsync()
        => _user.Has("*") ? await _db.Factories.Select(f => f.Id).ToListAsync()
            : await _db.Factories.Where(f => _db.UserFactories.Any(u => u.UserId == _user.UserId && u.FactoryId == f.Id)).Select(f => f.Id).ToListAsync();

    private async Task<Line> LineInScopeAsync(Guid lineId)
    {
        var line = await _db.Lines.FirstOrDefaultAsync(l => l.Id == lineId) ?? throw PlanException.NotFound("Line");
        if (!(await AllowedFactoryIdsAsync()).Contains(line.FactoryId)) throw PlanException.NotFound("Line");   // out of scope looks nonexistent
        return line;
    }

    // ---------------------------------------------------------------- context
    private static FactoryInfo ToFactoryInfo(Factory f, List<ShiftPattern> pattern)
    {
        var working = new bool[7]; var hours = new decimal?[7];
        for (var d = 0; d < 7; d++)
        {
            var row = pattern.FirstOrDefault(p => (int)p.Weekday == d);
            working[d] = row != null ? row.Hours > 0 : d != 0;        // no pattern saved → Monday–Saturday
            hours[d] = row != null && row.Hours > 0 ? row.Hours : null;
        }
        return new FactoryInfo(f.Id, f.EfficiencyMode, f.DefaultEfficiency, working, hours);
    }

    private async Task<PlanContext> BuildContextAsync(IReadOnlyCollection<Guid> lineIds, IEnumerable<Guid> oplIds)
    {
        var lines = await _db.Lines.Where(l => lineIds.Contains(l.Id)).ToListAsync();
   
        var fIds = lines.Select(l => l.FactoryId).Distinct().ToList();
        var factories = await _db.Factories.Where(f => fIds.Contains(f.Id)).ToListAsync();
        var patterns = await _db.ShiftPatterns.Where(p => fIds.Contains(p.FactoryId)).ToListAsync();
        var ctx = new PlanContext();
        foreach (var f in factories) ctx.Factories[f.Id] = ToFactoryInfo(f, patterns.Where(p => p.FactoryId == f.Id).ToList());
        foreach (var l in lines) ctx.Lines[l.Id] = new LineInfo(l.Id, l.FactoryId, l.DefaultOperators, l.DefaultHours);
        foreach (var g in (await _db.Holidays.Where(h => fIds.Contains(h.FactoryId)).ToListAsync()).GroupBy(h => h.FactoryId))
            ctx.Holidays[g.Key] = g.Select(h => h.Date).ToHashSet();
        foreach (var o in await _db.LineCalendars.Where(c => lineIds.Contains(c.LineId)).ToListAsync())
            ctx.Overrides[(o.LineId, o.Date)] = new DayOverride(o.Hours, o.Operators, o.IsWorkingDay);
        foreach (var c in await _db.LearningCurves.Include(c => c.Days).ToListAsync())
            ctx.Curves[c.Id] = c.Days.OrderBy(d => d.DayNo).Select(d => d.EfficiencyPct).ToList();
        foreach (var e in await _db.LineProductEfficiencies.Where(e => lineIds.Contains(e.LineId)).OrderBy(e => e.EffectiveFrom).ToListAsync())
            ctx.LineProductEff[(e.LineId, e.ProductTypeId)] = e.EfficiencyPct;
        var ids = oplIds.Distinct().ToList();
        var opls = await _db.Opls.Where(o => ids.Contains(o.Id)).ToListAsync();
        var orderIds = opls.Select(o => o.OrderId).Distinct().ToList();
        var products = await _db.OrderProducts.Where(p => orderIds.Contains(p.OrderId)).ToListAsync();
        foreach (var o in opls)
        {
            var smv = products.FirstOrDefault(p => p.OrderId == o.OrderId && p.ProductTypeId == o.ProductTypeId)?.Smv ?? 0;
            if (smv <= 0) throw PlanException.Rule($"OPL {o.UserOplId} has no SMV; set it on the order first.");
            ctx.Opls[o.Id] = new OplInfo(o.Id, o.OrderId, o.ProductTypeId, o.DeliveryDate, smv, o.EfficiencyOverride, o.OverridingFactor, o.LearningCurveId);
        }
        return ctx;
    }

    private static EngineDay ToEngineDay(StripDay d) => new(d.Date, d.PlannedQty, d.PlannedEffPct, 0);

    private async Task<Work> LoadWorkAsync(IEnumerable<Guid> lineIds, Dictionary<Guid, int>? versions)
    {
        var ids = lineIds.Distinct().ToList();
        var allowed = await AllowedFactoryIdsAsync();
        var lines = await _db.Lines.Where(l => ids.Contains(l.Id)).ToListAsync();
        if (lines.Count != ids.Count || lines.Any(l => !allowed.Contains(l.FactoryId))) throw PlanException.NotFound("Line");
        if (versions != null)
            foreach (var l in lines) if (versions.TryGetValue(l.Id, out var v) && v != l.Version) throw PlanException.Conflict();   // US-068 / TC-024
        var today = Clock.Today;
        var strips = await _db.Strips.Where(s => ids.Contains(s.LineId)).Include(s => s.Days.Where(d => d.Date <= today)).ToListAsync();
        var oplIds = strips.Select(s => s.OplId).Distinct().ToList();
        var w = new Work { Lines = lines, Strips = strips, Buffer = (await _db.AccountConfigs.FirstAsync()).SewingEndBufferDays };
        foreach (var o in await _db.Opls.Where(o => oplIds.Contains(o.Id)).Include(o => o.Order).ToListAsync()) { w.Opls[o.Id] = o; w.Orders[o.OrderId] = o.Order!; }
        return w;
    }

    private async Task AttachOplAsync(Work w, Guid oplId)
    {
        if (w.Opls.ContainsKey(oplId)) return;
        var o = await _db.Opls.Include(x => x.Order).Include(x => x.OrderSplit).FirstOrDefaultAsync(x => x.Id == oplId) ?? throw PlanException.NotFound("OPL");
        w.Opls[o.Id] = o; w.Orders[o.OrderId] = o.Order!;
    }

    // ---------------------------------------------------------------- run / recompute
    private async Task<PlanOutcome> RunAsync(IEnumerable<Guid> lineIds, Dictionary<Guid, int>? versions, Func<Work, Task<string>> mutate)
    {
        var w = await LoadWorkAsync(lineIds, versions);
        await using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            foreach (var st in w.Strips) w.TouchedOrders.Add(w.Opls[st.OplId].OrderId);
            var message = await mutate(w);
            await RecomputeAsync(w);
            foreach (var l in w.Lines) l.Version++;
            await _db.SaveChangesAsync();
            foreach (var orderId in w.TouchedOrders) await _tna.ApplyDateFromPlanAsync(orderId);
            await tx.CommitAsync();
            return new PlanOutcome(w.Lines.ToDictionary(l => l.Id, l => l.Version), w.Warnings, message);
        }
        catch (DbUpdateConcurrencyException) { await tx.RollbackAsync(); _db.ChangeTracker.Clear(); throw PlanException.Conflict(); }
        catch { await tx.RollbackAsync(); _db.ChangeTracker.Clear(); throw; }
    }

    /// <summary>PL-R3: re-flow and re-schedule every touched line; frozen (already worked) days are kept.</summary>
    private async Task RecomputeAsync(Work w)
    {
        var today = Clock.Today;
        var lineIds = w.Lines.Select(l => l.Id).ToList();
        var oplIds = w.Strips.Select(s => s.OplId).Distinct().ToList();
        var ctx = await BuildContextAsync(lineIds, oplIds);

        foreach (var s in w.Strips) w.TouchedOrders.Add(w.Opls[s.OplId].OrderId);

        PlanStrip ToPlan(Strip s)
        {
            IReadOnlyList<EngineDay>? frozen = null;
            if (w.FrozenOverride != null) frozen = w.FrozenOverride(s);
            else if (!w.Moved.Contains(s.Id) && s.StartDate <= today && s.Days.Count > 0)
                frozen = s.Days.Where(d => d.Date <= today).OrderBy(d => d.Date).Select(ToEngineDay).ToList();
            if (frozen is { Count: 0 }) frozen = null;
            var isNewStrip = _db.Entry(s).State == EntityState.Added;
            return new PlanStrip(s.Id, s.OplId, s.LineId, s.StartDate, s.Qty, s.EfficiencyOverride, s.OverridingFactor, s.LearningCurveId, frozen, w.ResumeFrom ?? today.AddDays(1),
                isNewStrip ? int.MaxValue : s.SequenceOnLine, w.Moved.Contains(s.Id));
        }

        var plans = w.Strips.ToDictionary(s => s.Id, ToPlan);
        var deleteFrozenFuture = new Dictionary<DateOnly, List<Guid>>(); var deleteAll = new List<Guid>();

        foreach (var lineId in lineIds)
        {
            var onLine = plans.Values.Where(p => p.LineId == lineId).ToList();
            var starts = PlanEngine.ReflowLine(ctx, lineId, onLine);
            var seq = 0;
            foreach (var p0 in onLine.OrderBy(p => starts[p.Id]).ThenBy(p => p.Fresh).ThenBy(p => p.Seq).ThenBy(p => p.Id))
            {
                var p = p0 with { StartDate = starts[p0.Id] };
                var sched = PlanEngine.Schedule(ctx, p);
                var strip = w.Strips.First(s => s.Id == p.Id);
                var isNew = _db.Entry(strip).State == EntityState.Added;
                strip.StartDate = sched.Start; strip.EndDate = sched.End; strip.SequenceOnLine = ++seq; strip.Version++;
                var frozenCount = p.Frozen?.Count ?? 0;
                if (!isNew)
                {
                    if (frozenCount > 0)
                    {
                        var cutoff = p.Frozen![^1].Date;
                        if (!deleteFrozenFuture.TryGetValue(cutoff, out var list)) deleteFrozenFuture[cutoff] = list = new();
                        list.Add(strip.Id);
                    }
                    else deleteAll.Add(strip.Id);
                }
                var lastFrozen = frozenCount > 0 ? p.Frozen![^1].Date : DateOnly.MinValue;
                foreach (var d in sched.Days.Where(d => d.Date > lastFrozen))
                    _db.StripDays.Add(new StripDay { StripId = strip.Id, Date = d.Date, PlannedQty = d.Qty, PlannedEffPct = Math.Round(d.Eff, 2) });   // explicit Add: a child with a preset key reached through a tracked parent would be treated as existing
                // delivery warning (PL-R4)
                var late = PlanEngine.Lateness(ctx, sched, w.Buffer);
                if (late > 0) w.Warnings.Add(new PlanWarning("MISSES_DELIVERY", late, strip.Id, w.Orders[w.Opls[strip.OplId].OrderId].OrderKey));
            }
        }
        // old future days are replaced by the freshly computed ones (executed inside the transaction, before SaveChanges inserts the new rows)
        if (deleteAll.Count > 0) await _db.StripDays.Where(d => deleteAll.Contains(d.StripId)).ExecuteDeleteAsync();
        foreach (var (cutoff, ids) in deleteFrozenFuture) await _db.StripDays.Where(d => ids.Contains(d.StripId) && d.Date > cutoff).ExecuteDeleteAsync();
    }

    private void AuditPlan(Work w, Strip? strip, Guid oplId, string action, string impact, object? before = null, object? after = null)
    {
        var order = w.Orders[w.Opls[oplId].OrderId];
        _audit.Record("Strip", strip?.Id.ToString(), action, "PLAN", impact, order, before, after);
    }

    private int RemainingForOpl(Work w, Opl opl, IEnumerable<Strip> allStripsOfOpl) => opl.Qty - allStripsOfOpl.Sum(s => s.Qty);

    private async Task<int> PlannedElsewhereAsync(Guid oplId, IEnumerable<Guid> exceptLineIds)
        => await _db.Strips.Where(s => s.OplId == oplId && !exceptLineIds.Contains(s.LineId)).SumAsync(s => (int?)s.Qty) ?? 0;

    // ---------------------------------------------------------------- actions
    /// <summary>PB-05: plan (the remaining quantity of) an OPL onto a line from a start date.</summary>
    public async Task<PlanOutcome> PlanOplAsync(Guid oplId, Guid lineId, DateOnly start, int? qty, Dictionary<Guid, int>? versions)
    {
        await LineInScopeAsync(lineId);
        return await RunAsync(new[] { lineId }, versions, async w =>
        {
            await AttachOplAsync(w, oplId);
            var opl = w.Opls[oplId];
            if (opl.Status == OplStatus.Closed) throw PlanException.Rule("This OPL is closed and can no longer be planned.");
            var split = await _db.OrderSplits.FirstAsync(x => x.Id == opl.OrderSplitId);
            var line = w.Lines[0];
            if (line.FactoryId != split.FactoryId) throw PlanException.Rule("This OPL is allocated to a different factory; drop it on one of that factory's lines.");
            var planned = await PlannedElsewhereAsync(oplId, Array.Empty<Guid>());
            var remaining = opl.Qty - planned;
            var q = qty ?? remaining;
            if (q <= 0) throw PlanException.Rule("Nothing left to plan for this OPL.");
            if (q > remaining) throw PlanException.Rule($"Only {remaining:N0} pcs are left to plan for this OPL.");
            var strip = new Strip { OplId = oplId, LineId = lineId, StartDate = start, EndDate = start, Qty = q };
            _db.Strips.Add(strip); w.Strips.Add(strip); w.Moved.Add(strip.Id);
            AuditPlan(w, strip, oplId, "Order planned on line", $"{q:N0} pcs on {line.Code} from {start:dd-MM-yyyy}");
            return $"Planned {q:N0} pcs.";
        });
    }

    /// <summary>PB-05: move or resize a strip to another line / date.</summary>
    public async Task<PlanOutcome> MoveStripAsync(Guid stripId, Guid lineId, DateOnly start, int? qty, Dictionary<Guid, int>? versions)
    {
        var src = await _db.Strips.Where(s => s.Id == stripId).Select(s => new { s.LineId }).FirstOrDefaultAsync() ?? throw PlanException.NotFound("Strip");
        await LineInScopeAsync(lineId);
        return await RunAsync(new[] { src.LineId, lineId }, versions, async w =>
        {
            var s = w.Strips.First(x => x.Id == stripId);
            if (s.StartDate <= Clock.Today && s.Days.Count > 0 && (s.StartDate != start || s.LineId != lineId))
                throw PlanException.Rule("This strip is already in production. Split off the remaining quantity to move it.");
            var opl = w.Opls[s.OplId];
            var split = await _db.OrderSplits.FirstAsync(x => x.Id == opl.OrderSplitId);
            var target = w.Lines.First(l => l.Id == lineId);
            if (target.FactoryId != split.FactoryId) throw PlanException.Rule("Strips can only move between lines of the OPL's own factory.");
            var from = w.Lines.First(l => l.Id == s.LineId);
            var oldQty = s.Qty;
            if (qty != null)
            {
                var elsewhere = await PlannedElsewhereAsync(opl.Id, Array.Empty<Guid>()) - s.Qty;
                if (qty <= 0 || qty > opl.Qty - elsewhere) throw PlanException.Rule($"Quantity must be between 1 and {opl.Qty - elsewhere:N0}.");
                s.Qty = qty.Value;
            }
            s.LineId = lineId; s.StartDate = start; w.Moved.Add(s.Id);
            AuditPlan(w, s, s.OplId, "Strip moved", $"{from.Code} → {target.Code}, start {start:dd-MM-yyyy}{(qty != null ? $", qty {oldQty:N0} → {s.Qty:N0}" : "")}");
            return "Strip moved.";
        });
    }

    public async Task<PlanOutcome> SplitAsync(Guid stripId, int firstQty, Guid? targetLineId, Dictionary<Guid, int>? versions)
    {
        var src = await _db.Strips.Where(s => s.Id == stripId).Select(s => s.LineId).Cast<Guid?>().FirstOrDefaultAsync() ?? throw PlanException.NotFound("Strip");
        var lines = new List<Guid> { src }; if (targetLineId != null) lines.Add(targetLineId.Value);
        return await RunAsync(lines, versions, async w =>
        {
            var s = w.Strips.First(x => x.Id == stripId);
            if (firstQty <= 0 || firstQty >= s.Qty) throw PlanException.Rule($"The first part must be between 1 and {s.Qty - 1:N0} pcs.");
            var worked = s.Days.Where(d => d.Date <= Clock.Today).Sum(d => d.PlannedQty);
            if (firstQty < worked) throw PlanException.Rule($"{worked:N0} pcs of this strip are already worked; the first part cannot be smaller.");
            var opl = w.Opls[s.OplId];
            var split = await _db.OrderSplits.FirstAsync(x => x.Id == opl.OrderSplitId);
            var target = targetLineId == null ? w.Lines.First(l => l.Id == s.LineId) : w.Lines.First(l => l.Id == targetLineId);
            if (target.FactoryId != split.FactoryId) throw PlanException.Rule("The second part must go to a line of the OPL's own factory.");
            var secondQty = s.Qty - firstQty;
            var sameLine = target.Id == s.LineId;
            s.Qty = firstQty;
            var second = new Strip { OplId = s.OplId, LineId = target.Id, Qty = secondQty, StartDate = sameLine ? s.EndDate.AddDays(1) : s.StartDate, Note = s.Note,
                EfficiencyOverride = s.EfficiencyOverride, OverridingFactor = s.OverridingFactor, LearningCurveId = s.LearningCurveId };
            _db.Strips.Add(second); w.Strips.Add(second); w.Moved.Add(second.Id);
            AuditPlan(w, s, s.OplId, "Strip split", $"{firstQty:N0} + {secondQty:N0} pcs{(sameLine ? "" : $" (second part → {target.Code})")}");
            return "Strip split.";
        });
    }

    public async Task<PlanOutcome> MergeAsync(IReadOnlyCollection<Guid> stripIds, Dictionary<Guid, int>? versions)
    {
        if (stripIds.Count < 1) throw PlanException.Rule("Choose a strip to merge.");
        var first = await _db.Strips.Where(s => s.Id == stripIds.First()).Select(s => new { s.LineId, s.OplId }).FirstOrDefaultAsync() ?? throw PlanException.NotFound("Strip");
        return await RunAsync(new[] { first.LineId }, versions, w =>
        {
            var picked = stripIds.Count > 1 ? w.Strips.Where(s => stripIds.Contains(s.Id)).ToList()
                : w.Strips.Where(s => s.OplId == first.OplId && s.LineId == first.LineId).ToList();   // single id: merge with the OPL's other strips on that line
            if (picked.Count < 2) throw PlanException.Rule("There is no other strip of this OPL on the same line to merge.");
            if (picked.Select(s => s.OplId).Distinct().Count() > 1 || picked.Select(s => s.LineId).Distinct().Count() > 1)
                throw PlanException.Rule("Only strips of the same OPL on the same line can be merged.");   // TC-023
            if (picked.Count(s => s.StartDate <= Clock.Today && s.Days.Count > 0) > 1) throw PlanException.Rule("Strips already in production cannot be merged together.");
            var keep = picked.OrderBy(s => s.StartDate).First();
            var total = picked.Sum(s => s.Qty);
            foreach (var s in picked.Where(s => s != keep)) { _db.Strips.Remove(s); w.Strips.Remove(s); }
            keep.Qty = total; w.Moved.Add(keep.Id);
            if (keep.Days.Count > 0) w.Moved.Remove(keep.Id);   // keep its worked history
            AuditPlan(w, keep, keep.OplId, "Strips merged", $"{picked.Count} strips → {total:N0} pcs");
            return Task.FromResult($"Merged into one strip of {total:N0} pcs.");
        });
    }

    /// <summary>Shift this strip and every later strip on the line by N days (negative = earlier).</summary>
    public async Task<PlanOutcome> ShiftAsync(Guid stripId, int days, Dictionary<Guid, int>? versions)
    {
        var src = await _db.Strips.Where(s => s.Id == stripId).Select(s => s.LineId).Cast<Guid?>().FirstOrDefaultAsync() ?? throw PlanException.NotFound("Strip");
        if (days == 0 || Math.Abs(days) > 365) throw PlanException.Rule("Shift between 1 and 365 days.");
        return await RunAsync(new[] { src }, versions, w =>
        {
            var s = w.Strips.First(x => x.Id == stripId);
            var affected = w.Strips.Where(x => x.LineId == s.LineId && x.StartDate >= s.StartDate).ToList();
            if (affected.Any(x => x.StartDate <= Clock.Today && x.Days.Count > 0)) throw PlanException.Rule("Strips already in production cannot be shifted.");
            foreach (var x in affected) { x.StartDate = x.StartDate.AddDays(days); w.Moved.Add(x.Id); }
            AuditPlan(w, s, s.OplId, "Orders shifted", $"{affected.Count} strip(s) {(days > 0 ? "+" : "")}{days} days from this strip");
            return Task.FromResult($"Shifted {affected.Count} strip(s).");
        });
    }

    public async Task<PlanOutcome> PullAsync(Guid lineId, Dictionary<Guid, int>? versions)
    {
        await LineInScopeAsync(lineId);
        return await RunAsync(new[] { lineId }, versions, async w =>
        {
            var ctx = await BuildContextAsync(new[] { lineId }, w.Strips.Select(s => s.OplId));
            var plans = w.Strips.Select(s => new PlanStrip(s.Id, s.OplId, s.LineId, s.StartDate, s.Qty, s.EfficiencyOverride, s.OverridingFactor, s.LearningCurveId,
                s.StartDate <= Clock.Today && s.Days.Count > 0 ? s.Days.OrderBy(d => d.Date).Select(ToEngineDay).ToList() : null, Clock.Today.AddDays(1))).ToList();
            var pulled = PlanEngine.Pull(ctx, lineId, plans);
            var moved = 0;
            foreach (var s in w.Strips) if (pulled.TryGetValue(s.Id, out var ns) && ns != s.StartDate) { s.StartDate = ns; w.Moved.Add(s.Id); moved++; }
            var line = w.Lines[0];
            var some = w.Strips.FirstOrDefault();
            if (some != null) AuditPlan(w, some, some.OplId, "Strips pulled", $"{line.Code}: {moved} strip(s) moved up");
            return $"Gaps closed on {line.Code}.";
        });
    }

    /// <summary>JIT: re-schedule so the strip finishes exactly at (delivery − buffer): earlier if it is late, later if it is early.</summary>
    public async Task<PlanOutcome> JitAsync(Guid stripId, Dictionary<Guid, int>? versions)
    {
        var src = await _db.Strips.Where(s => s.Id == stripId).Select(s => s.LineId).Cast<Guid?>().FirstOrDefaultAsync() ?? throw PlanException.NotFound("Strip");
        return await RunAsync(new[] { src }, versions, async w =>
        {
            var s = w.Strips.First(x => x.Id == stripId);
            if (s.StartDate <= Clock.Today && s.Days.Count > 0) throw PlanException.Rule("A strip already in production cannot be re-scheduled.");
            var ctx = await BuildContextAsync(new[] { s.LineId }, new[] { s.OplId });
            var required = PlanningRules.RequiredSewingEnd(w.Opls[s.OplId].DeliveryDate, w.Buffer);
            var plan = new PlanStrip(s.Id, s.OplId, s.LineId, s.StartDate, s.Qty, s.EfficiencyOverride, s.OverridingFactor, s.LearningCurveId);
            var cur = PlanEngine.Schedule(ctx, plan);
            var best = s.StartDate;
            if (cur.End > required)   // late: pull earlier, never before tomorrow
            {
                var d = s.StartDate; var floor = Clock.Today.AddDays(1);
                for (var g = 0; g < 365 && d > floor; g++) { d = d.AddDays(-1); best = d; if (PlanEngine.Schedule(ctx, plan with { StartDate = d }).End <= required) break; }
            }
            else                      // early: push later while it still finishes on time
            {
                var d = s.StartDate;
                for (var g = 0; g < 365; g++) { var n = d.AddDays(1); if (PlanEngine.Schedule(ctx, plan with { StartDate = n }).End > required) break; d = n; best = d; }
            }
            if (best == s.StartDate) throw PlanException.Rule("This strip already finishes just in time (or cannot move any earlier).");
            s.StartDate = best; w.Moved.Add(s.Id);
            AuditPlan(w, s, s.OplId, "JIT strip", $"start moved to {best:dd-MM-yyyy}");
            return $"Strip re-scheduled to start {best:dd-MM-yyyy}.";
        });
    }

    public async Task<PlanOutcome> UnloadAsync(Guid stripId, int? qty, Dictionary<Guid, int>? versions)
    {
        var src = await _db.Strips.Where(s => s.Id == stripId).Select(s => s.LineId).Cast<Guid?>().FirstOrDefaultAsync() ?? throw PlanException.NotFound("Strip");
        return await RunAsync(new[] { src }, versions, w =>
        {
            var s = w.Strips.First(x => x.Id == stripId);
            var worked = s.Days.Where(d => d.Date <= Clock.Today).Sum(d => d.PlannedQty);
            if (qty is { } q && q < s.Qty)
            {
                if (q <= 0) throw PlanException.Rule("Quantity to unload must be greater than 0.");
                if (s.Qty - q < worked) throw PlanException.Rule($"{worked:N0} pcs are already worked; at most {s.Qty - worked:N0} can be unloaded.");
                s.Qty -= q;
                AuditPlan(w, s, s.OplId, "Strip unloaded (partly)", $"{q:N0} pcs back to the order list");
                return Task.FromResult($"Unloaded {q:N0} pcs.");
            }
            if (worked > 0) throw PlanException.Rule($"{worked:N0} pcs are already worked; unload at most {s.Qty - worked:N0}.");
            AuditPlan(w, s, s.OplId, "Strip unloaded", $"whole strip ({s.Qty:N0} pcs) removed");
            _db.Strips.Remove(s); w.Strips.Remove(s);
            return Task.FromResult("Strip unloaded.");
        });
    }

    public async Task<PlanOutcome> UpdateStripAsync(Guid stripId, Action<Strip> patch, string action, string impact, Dictionary<Guid, int>? versions)
    {
        var src = await _db.Strips.Where(s => s.Id == stripId).Select(s => s.LineId).Cast<Guid?>().FirstOrDefaultAsync() ?? throw PlanException.NotFound("Strip");
        return await RunAsync(new[] { src }, versions, w =>
        {
            var s = w.Strips.First(x => x.Id == stripId);
            patch(s);
            AuditPlan(w, s, s.OplId, action, impact);
            return Task.FromResult(action + ".");
        });
    }

    public async Task<PlanOutcome> UpdateOplAsync(Guid oplId, Action<Opl> patch, string action, string impact, Dictionary<Guid, int>? versions = null)
    {
        var lineIds = await _db.Strips.Where(s => s.OplId == oplId).Select(s => s.LineId).Distinct().ToListAsync();
        if (lineIds.Count == 0)
        {
            var o = await _db.Opls.Include(x => x.Order).FirstOrDefaultAsync(x => x.Id == oplId) ?? throw PlanException.NotFound("OPL");
            patch(o); _audit.Record("Opl", o.Id.ToString(), action, "PLAN", impact, o.Order);
            await _db.SaveChangesAsync();
            return new PlanOutcome(new(), new(), action + ".");
        }
        return await RunAsync(lineIds, versions, async w =>
        {
            await AttachOplAsync(w, oplId);
            var o = w.Opls[oplId]; patch(o);
            AuditPlan(w, null, oplId, action, impact);
            return action + ".";
        });
    }

    /// <summary>Re-flow the strips of these lines after their defaults (operators, hours, working days) changed. The change itself must already be saved.</summary>
    public async Task<PlanOutcome?> ReflowLinesAsync(IReadOnlyCollection<Guid> lineIds, string reason)
    {
        var withStrips = await _db.Strips.Where(s => lineIds.Contains(s.LineId)).Select(s => s.LineId).Distinct().ToListAsync();
        if (withStrips.Count == 0) return null;
        return await RunAsync(withStrips, null, _ => Task.FromResult(reason));
    }

    public async Task SetLineProductEfficiencyAsync(Guid lineId, Guid productTypeId, decimal? pct, Dictionary<Guid, int>? versions)
    {
        var line = await LineInScopeAsync(lineId);
        if (pct is { } p && (p < 1 || p > 150)) throw PlanException.Rule("Efficiency must be between 1 and 150%.");
        await RunAsync(new[] { lineId }, versions, async w =>
        {
            var row = await _db.LineProductEfficiencies.FirstOrDefaultAsync(e => e.LineId == lineId && e.ProductTypeId == productTypeId);
            if (pct is null) { if (row != null) _db.LineProductEfficiencies.Remove(row); }
            else if (row is null) _db.LineProductEfficiencies.Add(new LineProductEfficiency { LineId = lineId, ProductTypeId = productTypeId, EfficiencyPct = pct.Value, EffectiveFrom = Clock.Today.AddDays(1) });
            else { row.EfficiencyPct = pct.Value; row.EffectiveFrom = Clock.Today.AddDays(1); }
            _audit.Record("LineProductEfficiency", lineId.ToString(), pct is null ? "Product line efficiency reset" : "Product line efficiency set", "PLAN", $"{line.Code}: {(pct is null ? "factory default" : pct + "%")} from tomorrow");
            await _db.SaveChangesAsync();   // persist before re-flow reads the efficiency
            return "Saved.";
        });
    }

    /// <summary>OR-R1: closing an OPL stops further planning; its unplanned quantity is reported as short.</summary>
    public async Task<int> CloseOplAsync(Guid oplId)
    {
        var o = await _db.Opls.Include(x => x.Order).FirstOrDefaultAsync(x => x.Id == oplId) ?? throw PlanException.NotFound("OPL");
        if (!(await AllowedFactoryIdsAsync()).Contains((await _db.OrderSplits.FirstAsync(s => s.Id == o.OrderSplitId)).FactoryId)) throw PlanException.NotFound("OPL");
        if (o.Status == OplStatus.Closed) throw PlanException.Rule("The OPL is already closed.");
        var planned = await _db.Strips.Where(s => s.OplId == oplId).SumAsync(s => (int?)s.Qty) ?? 0;
        var @short = Math.Max(0, o.Qty - planned);
        o.Status = OplStatus.Closed;
        _audit.Record("Opl", oplId.ToString(), "Closed OPL", "PLAN", $"{o.UserOplId}: {@short:N0} pcs reported short", o.Order);
        await _db.SaveChangesAsync();
        return @short;
    }

    // ---------------------------------------------------------------- calendar (PB-09)
    public record CalendarDay(DateOnly Date, decimal Hours, int Operators, int QualityInspectors, int Ironmen, int Helpers, bool IsWorking, bool IsHoliday, bool IsOverride, string? Note);

    public async Task<List<CalendarDay>> GetCalendarAsync(Guid lineId, DateOnly from, DateOnly to)
    {
        var line = await LineInScopeAsync(lineId);
        if (to < from || (to.DayNumber - from.DayNumber) > 400) throw PlanException.Rule("Choose a range of up to 400 days.");
        var ctx = await BuildContextAsync(new[] { lineId }, Array.Empty<Guid>());
        var info = ctx.Lines[lineId];
        var rows = (await _db.LineCalendars.Where(c => c.LineId == lineId && c.Date >= from && c.Date <= to).ToListAsync()).ToDictionary(c => c.Date);
        var res = new List<CalendarDay>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var (ops, hrs) = PlanEngine.DayCapacity(ctx, info, d);
            var hol = ctx.Holidays.TryGetValue(line.FactoryId, out var h) && h.Contains(d);
            rows.TryGetValue(d, out var r);
            res.Add(new CalendarDay(d, hrs, ops, r?.QualityInspectors ?? 0, r?.Ironmen ?? 0, r?.Helpers ?? 0, PlanEngine.IsWorkingDay(ctx, info, d), hol, r != null, r?.Note));
        }
        return res;
    }

    public record CalendarEdit(decimal? Hours, int? Operators, int? QualityInspectors, int? Ironmen, int? Helpers, string? Note,
        bool IncludeNonWorking, bool IncludeHolidays, bool ResetHours, bool ResetOperators, bool ResetAll);

    /// <summary>PB-09: apply hours / workforce over a date range. Takes effect from tomorrow; past days are history.</summary>
    public async Task<PlanOutcome> PutCalendarAsync(Guid lineId, DateOnly from, DateOnly to, CalendarEdit e, Dictionary<Guid, int>? versions)
    {
        var line = await LineInScopeAsync(lineId);
        if (to < from || (to.DayNumber - from.DayNumber) > 400) throw PlanException.Rule("Choose a range of up to 400 days.");
        if (e.Hours is < 0 or > 24) throw PlanException.Rule("Hours must be between 0 and 24.");
        if (e.Operators is < 0 || e.QualityInspectors is < 0 || e.Ironmen is < 0 || e.Helpers is < 0) throw PlanException.Rule("Workforce counts cannot be negative.");
        var tomorrow = Clock.Today.AddDays(1);
        if (from < tomorrow) from = tomorrow;
        if (to < from) throw PlanException.Rule("Hours and workforce changes apply from tomorrow; choose a later date range.");
        return await RunAsync(new[] { lineId }, versions, async w =>
        {
            var ctx = await BuildContextAsync(new[] { lineId }, Array.Empty<Guid>());
            var info = ctx.Lines[lineId]; var f = ctx.Factories[line.FactoryId];
            var existing = (await _db.LineCalendars.Where(c => c.LineId == lineId && c.Date >= from && c.Date <= to).ToListAsync()).ToDictionary(c => c.Date);
            var changed = 0;
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var weekdayOff = !f.WorkingWeekdays[(int)d.DayOfWeek];
                var hol = ctx.Holidays.TryGetValue(line.FactoryId, out var hs) && hs.Contains(d);
                if (weekdayOff && !e.IncludeNonWorking) continue;
                if (hol && !e.IncludeHolidays) continue;
                existing.TryGetValue(d, out var row);
                if (e.ResetAll) { if (row != null) { _db.LineCalendars.Remove(row); changed++; } continue; }
                if (row is null)
                {
                    row = new LineCalendar { LineId = lineId, Date = d, Hours = f.ShiftHours[(int)d.DayOfWeek] ?? line.DefaultHours, Operators = line.DefaultOperators, IsWorkingDay = !(weekdayOff || hol) };
                    _db.LineCalendars.Add(row);
                }
                if (e.ResetHours) row.Hours = f.ShiftHours[(int)d.DayOfWeek] ?? line.DefaultHours;
                else if (e.Hours is { } h) row.Hours = h;
                if (e.ResetOperators) row.Operators = line.DefaultOperators;
                else if (e.Operators is { } o) row.Operators = o;
                if (e.QualityInspectors is { } qi) row.QualityInspectors = qi;
                if (e.Ironmen is { } im) row.Ironmen = im;
                if (e.Helpers is { } hp) row.Helpers = hp;
                if (e.Note != null) row.Note = e.Note;
                if (e.Hours != null || e.ResetHours) row.IsWorkingDay = row.Hours > 0;
                else if ((weekdayOff || hol) && (e.IncludeNonWorking || e.IncludeHolidays) && (e.Operators != null)) row.IsWorkingDay = row.Hours > 0;
                changed++;
            }
            _audit.Record("LineCalendar", lineId.ToString(), "Line calendar updated", "CAPACITY", $"{line.Code} {from:dd-MM-yyyy} → {to:dd-MM-yyyy}: {changed} day(s)");
            await _db.SaveChangesAsync();   // persist before re-flow reads the overrides
            return $"Updated {changed} day(s); the plan was re-flowed from tomorrow.";
        });
    }

    // ---------------------------------------------------------------- recalibrate
    /// <summary>
    /// PB-03 / US-069: replace past planned output with produced quantities and re-plan the remaining quantity from today.
    /// Strips with no produced quantity recorded for their past days are left alone (no data is not "zero produced").
    /// </summary>
    public async Task<(BackgroundTask Task, PlanOutcome? Outcome)> RecalibrateAsync()
    {
        var today = Clock.Today;
        var task = new BackgroundTask { Name = "Recalibrate on actuals", Action = "RECALIBRATE", StartedAt = DateTime.UtcNow, Status = JobStatus.Running };
        _db.BackgroundTasks.Add(task); await _db.SaveChangesAsync();
        try
        {
            var allowed = await AllowedFactoryIdsAsync();
            var lineIds = await _db.Strips.Where(s => allowed.Contains(s.Line!.FactoryId) && s.StartDate < today).Select(s => s.LineId).Distinct().ToListAsync();
            if (lineIds.Count == 0) return await FinishTask(task, null, new { strips = 0, message = "No strips have started yet." });
            var lines = lineIds;
            // rewrite the past of each started strip with actuals
            var w = await LoadWorkAsync(lines, null);
            var started = w.Strips.Where(s => s.StartDate < today).ToList();
            var oplIds = started.Select(s => s.OplId).Distinct().ToList();
            var produced = await _db.ProducedQtys.Where(p => oplIds.Contains(p.OplId) && p.Date < today && p.Department == "Sewing").ToListAsync();
            var updated = 0;
            var frozen = new Dictionary<Guid, IReadOnlyList<EngineDay>>();
            var stripIds = started.Select(s => s.Id).ToList();
            var pastDays = await _db.StripDays.Where(d => stripIds.Contains(d.StripId) && d.Date < today).ToListAsync();
            await using var tx = await _db.Database.BeginTransactionAsync();
            foreach (var s in started)
            {
                var actual = produced.Where(p => p.OplId == s.OplId && p.LineId == s.LineId).GroupBy(p => p.Date).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
                if (actual.Count == 0) continue;
                var days = pastDays.Where(d => d.StripId == s.Id).ToList();
                foreach (var d in days) { d.ActualQty = actual.GetValueOrDefault(d.Date); d.PlannedQty = d.ActualQty.Value; }
                foreach (var (date, q) in actual.Where(a => days.All(d => d.Date != a.Key)))
                { var nd = new StripDay { StripId = s.Id, Date = date, PlannedQty = q, PlannedEffPct = 0, ActualQty = q }; _db.StripDays.Add(nd); days.Add(nd); }
                var total = days.Sum(d => d.PlannedQty);
                if (total > s.Qty) s.Qty = total;   // over-produced: the strip is complete at what was made
                frozen[s.Id] = days.OrderBy(d => d.Date).Select(ToEngineDay).ToList();
                updated++;
            }
            if (updated == 0) { await tx.RollbackAsync(); return await FinishTask(task, null, new { strips = 0, message = "No produced quantities were found for started strips." }); }
            await _db.SaveChangesAsync();
            // re-load days <= today for the engine, then re-plan from today with the new history
            w.FrozenOverride = s => frozen.TryGetValue(s.Id, out var f) ? f : (s.StartDate <= today && s.Days.Count > 0 ? s.Days.Where(d => d.Date <= today).OrderBy(d => d.Date).Select(ToEngineDay).ToList() : null);
            w.ResumeFrom = today;
            AuditRecal(w, updated);
            await RecomputeAsync(w);
            foreach (var l in w.Lines) l.Version++;
            await _db.SaveChangesAsync();
            foreach (var o in w.TouchedOrders) await _tna.ApplyDateFromPlanAsync(o);
            await tx.CommitAsync();
            var outcome = new PlanOutcome(w.Lines.ToDictionary(l => l.Id, l => l.Version), w.Warnings, $"Recalibrated {updated} strip(s).");
            return await FinishTask(task, outcome, new { strips = updated, lines = w.Lines.Count });
        }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            var t = await _db.BackgroundTasks.FirstAsync(x => x.Id == task.Id);
            t.Status = JobStatus.Failed; t.CompletedAt = DateTime.UtcNow; t.ResultJson = System.Text.Json.JsonSerializer.Serialize(new { error = ex.Message });
            await _db.SaveChangesAsync();
            throw;
        }
    }

    private void AuditRecal(Work w, int updated) => _audit.Record("Plan", null, "Recalibrated on actuals", "PLAN", $"{updated} strip(s) updated from produced quantities");

    private async Task<(BackgroundTask, PlanOutcome?)> FinishTask(BackgroundTask task, PlanOutcome? outcome, object result)
    {
        var t = await _db.BackgroundTasks.FirstAsync(x => x.Id == task.Id);
        t.Status = JobStatus.Succeeded; t.CompletedAt = DateTime.UtcNow; t.ResultJson = System.Text.Json.JsonSerializer.Serialize(result);
        await _db.SaveChangesAsync();
        return (t, outcome);
    }

    // ---------------------------------------------------------------- previews (drag feedback)
    /// <summary>PB-05: while dragging, show the computed end date and a delivery warning without saving anything.</summary>
    public async Task<PreviewResult> PreviewAsync(Guid? oplId, Guid? stripId, Guid lineId, DateOnly start)
    {
        await LineInScopeAsync(lineId);
        Guid opl; int qty; Strip? existing = null;
        if (stripId != null)
        {
            existing = await _db.Strips.FirstOrDefaultAsync(s => s.Id == stripId) ?? throw PlanException.NotFound("Strip");
            opl = existing.OplId; qty = existing.Qty;
        }
        else if (oplId != null)
        {
            var o = await _db.Opls.FirstOrDefaultAsync(x => x.Id == oplId) ?? throw PlanException.NotFound("OPL");
            opl = o.Id; qty = o.Qty - (await _db.Strips.Where(s => s.OplId == oplId).SumAsync(s => (int?)s.Qty) ?? 0);
            if (qty <= 0) throw PlanException.Rule("Nothing left to plan for this OPL.");
        }
        else throw PlanException.Rule("Provide an OPL or a strip.");
        var ctx = await BuildContextAsync(new[] { lineId }, new[] { opl });
        var buffer = (await _db.AccountConfigs.FirstAsync()).SewingEndBufferDays;
        var sched = PlanEngine.Schedule(ctx, new PlanStrip(existing?.Id ?? Guid.NewGuid(), opl, lineId, start, qty, existing?.EfficiencyOverride, existing?.OverridingFactor, existing?.LearningCurveId));
        return new PreviewResult(sched.Start, sched.End, sched.Days.Count, PlanEngine.Lateness(ctx, sched, buffer), qty);
    }
}
