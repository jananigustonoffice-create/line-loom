using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

// ====================================================================== Management dashboard: decision-oriented view for owners / GMs
public record MgmtKpi(string Key, string Label, string Value, string Sub, string Tone, string Href);
public record MgmtWeek(DateOnly Start, decimal CapacitySah, decimal LoadSah)
{
    public decimal Util => CapacitySah > 0 ? LoadSah / CapacitySah * 100 : 0;
}
public record MgmtDay(DateOnly Date, decimal PlannedEff, decimal ActualEff, int Planned, int Produced);
public record MgmtFactory(Guid Id, string Code, string Name, int Lines, decimal Util, decimal Eff7, decimal Attain7, int Orders, int LateOrders, decimal SpareSah);
public record MgmtBuyer(string Name, int OnTrack, int AtRisk, int Unplanned)
{
    public int Total => OnTrack + AtRisk + Unplanned;
}
public record MgmtShipment(Guid Id, string Key, string Buyer, string Style, DateOnly Delivery, int Qty, int PlannedPct, int ProducedPct, string Status, string Tone);
public record MgmtDecision(int Severity, string Tone, string Title, string Detail, string Action, string Href);
public record MgmtStage(string Stage, int Overdue, int Critical);
/// <summary>One sewing line's load per week (percent of capacity; -1 = no capacity that week).</summary>
public record MgmtLineRow(string Factory, string Line, List<decimal> Util, List<decimal> Load, List<decimal> Cap);
/// <summary>Free SAH per week from today onward, per factory — feeds the "can we take this order?" simulator.</summary>
public record MgmtFactoryCap(string Name, List<decimal> Free);
public record MgmtRisk(Guid Id, string Key, string Buyer, string Style, DateOnly Delivery, int Qty, int LateDays, string Factories, string Action, string Why, string Tone);

public class MgmtResult
{
    public List<MgmtKpi> Kpis { get; set; } = new();
    public List<MgmtWeek> Weeks { get; set; } = new();
    public List<MgmtDay> Days { get; set; } = new();
    public List<MgmtFactory> Factories { get; set; } = new();
    public List<MgmtBuyer> Buyers { get; set; } = new();
    public List<MgmtShipment> Shipments { get; set; } = new();
    public List<MgmtDecision> Decisions { get; set; } = new();
    public List<MgmtStage> Stages { get; set; } = new();
    public List<MgmtLineRow> LineRows { get; set; } = new();
    public List<MgmtFactoryCap> FactoryCaps { get; set; } = new();
    public List<MgmtRisk> Risks { get; set; } = new();
    public int BufferDays { get; set; }
    public int PendingApprovals { get; set; }
    public int HealthScore { get; set; }
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}

public class ManagementService
{
    private readonly LineLoomDbContext _db;
    private readonly ScopeService _scope;
    private readonly InsightsService _insights;
    public ManagementService(LineLoomDbContext db, ScopeService scope, InsightsService insights) { _db = db; _scope = scope; _insights = insights; }

    private static string D(DateOnly d) => d.ToString("dd MMM");

    public async Task<MgmtResult> BuildAsync(Guid? factoryId, int weeks)
    {
        var today = Clock.Today;
        var r = new MgmtResult();

        // ---------------------------------------------------------------- scope: factories, lines, orders
        var factories = await _scope.Factories(_db).Where(f => factoryId == null || f.Id == factoryId).OrderBy(f => f.Name).ToListAsync();
        var fIds = factories.Select(f => f.Id).ToList();
        var lines = await _db.Lines.Where(l => fIds.Contains(l.FactoryId) && l.IsActive).ToListAsync();
        var lineIds = lines.Select(l => l.Id).ToList();
        var lineFactory = lines.ToDictionary(l => l.Id, l => l.FactoryId);
        var effByFactory = factories.ToDictionary(f => f.Id, f => f.DefaultEfficiency > 0 ? f.DefaultEfficiency : 60m);

        var facts = await _insights.OrderFactsAsync();
        var factIds = facts.Select(f => f.Id).ToList();
        var splits = await _db.OrderSplits.Where(s => factIds.Contains(s.OrderId)).Select(s => new { s.OrderId, s.FactoryId }).ToListAsync();
        if (factoryId != null)
        {
            var inFactory = splits.Where(s => s.FactoryId == factoryId).Select(s => s.OrderId).ToHashSet();
            facts = facts.Where(f => inFactory.Contains(f.Id)).ToList();
            factIds = facts.Select(f => f.Id).ToList();
        }

        // ---------------------------------------------------------------- capacity vs load, by week
        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));   // Monday
        var horizonEnd = weekStart.AddDays(7 * weeks - 1);
        var histFrom = today.AddDays(-14);
        var avail = await AvailableMinutesAsync(lines, histFrom, horizonEnd);   // (line, date) -> minutes at 100%

        var stripDays = await _db.StripDays.Where(d => d.Date >= histFrom && d.Date <= horizonEnd && lineIds.Contains(d.Strip!.LineId))
            .Select(d => new { d.Date, d.Strip!.LineId, d.PlannedQty, d.Strip.Opl!.OrderId, d.Strip.Opl.ProductTypeId }).ToListAsync();
        var produced = await _db.ProducedQtys.Where(p => p.Date >= histFrom && p.Date < today && p.Department == "Sewing" && lineIds.Contains(p.LineId))
            .Select(p => new { p.Date, p.LineId, p.Qty, p.Opl!.OrderId, p.Opl.ProductTypeId }).ToListAsync();
        var smvIds = stripDays.Select(s => s.OrderId).Concat(produced.Select(p => p.OrderId)).Distinct().ToList();
        var smv = (await _db.OrderProducts.Where(p => smvIds.Contains(p.OrderId)).Select(p => new { p.OrderId, p.ProductTypeId, p.Smv }).ToListAsync())
            .GroupBy(p => (p.OrderId, p.ProductTypeId)).ToDictionary(g => g.Key, g => g.First().Smv);
        decimal Sah(Guid order, Guid pt, int qty) => qty * smv.GetValueOrDefault((order, pt)) / 60m;

        decimal CapSah(Guid line, DateOnly d) => avail.GetValueOrDefault((line, d)) / 60m * effByFactory[lineFactory[line]] / 100m;

        for (var w = 0; w < weeks; w++)
        {
            var s = weekStart.AddDays(7 * w); var e = s.AddDays(6);
            var cap = 0m;
            foreach (var l in lineIds) for (var d = s; d <= e; d = d.AddDays(1)) cap += CapSah(l, d);
            var load = stripDays.Where(x => x.Date >= s && x.Date <= e).Sum(x => Sah(x.OrderId, x.ProductTypeId, x.PlannedQty));
            r.Weeks.Add(new MgmtWeek(s, Math.Round(cap), Math.Round(load)));
        }

        // ---------------------------------------------------------------- line x week heatmap + free capacity per factory (from today)
        var lineNames = await _db.Lines.Where(l => lineIds.Contains(l.Id)).Select(l => new { l.Id, l.Code, F = l.Factory!.Code }).ToListAsync();
        foreach (var ln in lineNames.OrderBy(l => l.F).ThenBy(l => l.Code))
        {
            var util = new List<decimal>(); var loads = new List<decimal>(); var caps = new List<decimal>();
            foreach (var w in r.Weeks)
            {
                var e = w.Start.AddDays(6); decimal cap = 0;
                for (var d = w.Start; d <= e; d = d.AddDays(1)) cap += CapSah(ln.Id, d);
                var load = stripDays.Where(x => x.LineId == ln.Id && x.Date >= w.Start && x.Date <= e).Sum(x => Sah(x.OrderId, x.ProductTypeId, x.PlannedQty));
                util.Add(cap > 0 ? Math.Round(load / cap * 100) : -1); loads.Add(Math.Round(load)); caps.Add(Math.Round(cap));
            }
            r.LineRows.Add(new MgmtLineRow(ln.F, ln.Code, util, loads, caps));
        }
        foreach (var f in factories)
        {
            var fl = lines.Where(l => l.FactoryId == f.Id).Select(l => l.Id).ToHashSet();
            var free = new List<decimal>();
            foreach (var w in r.Weeks)
            {
                var s = w.Start < today ? today : w.Start; var e = w.Start.AddDays(6); decimal cap = 0;
                foreach (var l in fl) for (var d = s; d <= e; d = d.AddDays(1)) cap += CapSah(l, d);
                var load = stripDays.Where(x => fl.Contains(x.LineId) && x.Date >= s && x.Date <= e).Sum(x => Sah(x.OrderId, x.ProductTypeId, x.PlannedQty));
                free.Add(Math.Max(0, Math.Round(cap - load)));
            }
            if (fl.Count > 0) r.FactoryCaps.Add(new MgmtFactoryCap(f.Name, free));
        }
        r.BufferDays = (await _db.AccountConfigs.FirstAsync()).SewingEndBufferDays;

        // ---------------------------------------------------------------- efficiency trend, last 14 days
        for (var d = histFrom; d < today; d = d.AddDays(1))
        {
            var am = lineIds.Sum(l => avail.GetValueOrDefault((l, d)));
            if (am <= 0) continue;
            var pd = stripDays.Where(x => x.Date == d).ToList(); var pr = produced.Where(x => x.Date == d).ToList();
            var ps = pd.Sum(x => Sah(x.OrderId, x.ProductTypeId, x.PlannedQty)); var asah = pr.Sum(x => Sah(x.OrderId, x.ProductTypeId, x.Qty));
            r.Days.Add(new MgmtDay(d, Math.Round(ps * 60 / am * 100, 1), Math.Round(asah * 60 / am * 100, 1), pd.Sum(x => x.PlannedQty), pr.Sum(x => x.Qty)));
        }

        // ---------------------------------------------------------------- factory scorecard
        var d7 = today.AddDays(-7); var h4 = weekStart.AddDays(28);
        foreach (var f in factories)
        {
            var fl = lines.Where(l => l.FactoryId == f.Id).Select(l => l.Id).ToHashSet();
            decimal cap = 0, load, am7 = 0;
            foreach (var l in fl) for (var d = today; d < h4; d = d.AddDays(1)) cap += CapSah(l, d);
            load = stripDays.Where(x => fl.Contains(x.LineId) && x.Date >= today && x.Date < h4).Sum(x => Sah(x.OrderId, x.ProductTypeId, x.PlannedQty));
            foreach (var l in fl) for (var d = d7; d < today; d = d.AddDays(1)) am7 += avail.GetValueOrDefault((l, d));
            var act7 = produced.Where(x => fl.Contains(x.LineId) && x.Date >= d7).ToList();
            var pl7 = stripDays.Where(x => fl.Contains(x.LineId) && x.Date >= d7 && x.Date < today).Sum(x => x.PlannedQty);
            var eff7 = am7 > 0 ? act7.Sum(x => Sah(x.OrderId, x.ProductTypeId, x.Qty)) * 60 / am7 * 100 : 0;
            var attain = pl7 > 0 ? act7.Sum(x => x.Qty) * 100m / pl7 : 0;
            var fOrders = splits.Where(s => s.FactoryId == f.Id).Select(s => s.OrderId).ToHashSet();
            var fFacts = facts.Where(x => fOrders.Contains(x.Id)).ToList();
            r.Factories.Add(new MgmtFactory(f.Id, f.Code, f.Name, fl.Count, cap > 0 ? Math.Round(load / cap * 100) : 0, Math.Round(eff7, 1), Math.Round(attain),
                fFacts.Count, fFacts.Count(x => x.Planned > 0 && x.LateDays > 0), Math.Max(0, Math.Round(cap - load))));
        }

        // ---------------------------------------------------------------- delivery exposure by buyer (pieces)
        int Unplanned(OrderFact x) => Math.Max(0, x.Qty - x.Planned);
        r.Buyers = facts.GroupBy(x => x.Buyer).Select(g => new MgmtBuyer(g.Key,
                g.Where(x => x.LateDays <= 0).Sum(x => Math.Min(x.Planned, x.Qty)),
                g.Where(x => x.LateDays > 0).Sum(x => Math.Min(x.Planned, x.Qty)),
                g.Sum(Unplanned)))
            .Where(b => b.Total > 0).OrderByDescending(b => b.Total).Take(8).ToList();

        // ---------------------------------------------------------------- shipments due in the next 30 days
        (string, string) Status(OrderFact x) =>
            !x.Allocated ? ("Not allocated", "bad")
            : x.Planned == 0 ? ("Not planned", "bad")
            : x.LateDays > 0 ? ($"{x.LateDays}d late", "bad")
            : x.Planned < x.Qty ? ("Part planned", "warn")
            : ("On track", "ok");
        r.Shipments = facts.Where(x => x.Delivery is { } d && d >= today && d <= today.AddDays(30)).OrderBy(x => x.Delivery).Take(15).Select(x =>
        {
            var (st, tone) = Status(x);
            return new MgmtShipment(x.Id, x.Key, x.Buyer, x.Style, x.Delivery!.Value, x.Qty, x.Qty > 0 ? Math.Min(100, x.Planned * 100 / x.Qty) : 0,
                x.Qty > 0 ? Math.Min(100, x.Produced * 100 / x.Qty) : 0, st, tone);
        }).ToList();

        // ---------------------------------------------------------------- TnA risk
        var overdue = await _db.TnaSteps.Where(s => factIds.Contains(s.OrderId) && s.Status != StepStatus.Done && s.TargetDate < today)
            .Select(s => new { Stage = s.TemplateStep!.LibraryStep!.Stage, s.TemplateStep.Critical, s.OrderId, s.TargetDate }).ToListAsync();
        r.Stages = Enum.GetValues<TnaStage>().Select(st => new MgmtStage(TnaRules.StageLabel(st), overdue.Count(o => o.Stage == st), overdue.Count(o => o.Stage == st && o.Critical))).ToList();
        r.PendingApprovals = await _db.ApprovalRequests.CountAsync(a => a.Status == ApprovalStatus.Pending && factIds.Contains(a.TnaStep!.OrderId));

        // material readiness for orders that start sewing in the next 14 days
        var startingSoon = facts.Where(x => x.Psd is { } p && p >= today && p <= today.AddDays(14)).ToDictionary(x => x.Id);
        var soonIds = startingSoon.Keys.ToList();
        var shortMaterial = (await _db.MaterialLines.Where(m => soonIds.Contains(m.OrderId) && m.InhouseQty < m.RequiredQty).Select(m => m.OrderId).Distinct().ToListAsync());

        // ---------------------------------------------------------------- orders at risk, with a recommended action
        var lateFacts = facts.Where(x => x.Planned > 0 && x.LateDays > 0).OrderByDescending(x => x.LateDays).Take(10).ToList();
        var lateIds = lateFacts.Select(x => x.Id).ToList();
        var orderSmv = (await _db.OrderProducts.Where(p => lateIds.Contains(p.OrderId)).Select(p => new { p.OrderId, p.Smv }).ToListAsync())
            .GroupBy(p => p.OrderId).ToDictionary(g => g.Key, g => g.Average(x => x.Smv));
        var freeNear = r.FactoryCaps.Select(c => (c.Name, Free: c.Free.Take(4).Sum())).OrderByDescending(c => c.Free).ToList();
        foreach (var x in lateFacts)
        {
            var remainingSah = Math.Max(0, x.Qty - x.Produced) * orderSmv.GetValueOrDefault(x.Id) / 60m;
            var other = freeNear.FirstOrDefault(c => !x.Factories.Contains(c.Name) && c.Free >= remainingSah * .5m && remainingSah > 0);
            var (action, why, tone) =
                x.LateDays <= 3 ? ("Approve overtime", $"Only {x.LateDays} day(s) over — a few overtime shifts recover it.", "warn")
                : other.Name != null ? ($"Split to {other.Name}", $"{other.Name} has {other.Free:N0} SAH free in 4 weeks; the order needs ~{remainingSah:N0} SAH.", "info")
                : x.LateDays <= 10 ? ("Add a line / re-sequence", "No other factory has room — bring it forward on the board ahead of later deliveries.", "warn")
                : ("Renegotiate ship date", $"{x.LateDays} days late with no spare capacity — agree a new date with {x.Buyer} now, not at ship time.", "bad");
            r.Risks.Add(new MgmtRisk(x.Id, x.Key, x.Buyer, x.Style, x.Delivery ?? today, x.Qty, x.LateDays, x.Factories, action, why, tone));
        }

        // ---------------------------------------------------------------- headline KPIs
        var totalQty = facts.Sum(x => x.Qty);
        var onTrackQty = facts.Where(x => x.LateDays <= 0).Sum(x => Math.Min(x.Planned, x.Qty));
        var atRiskQty = facts.Where(x => x.LateDays > 0).Sum(x => Math.Min(x.Planned, x.Qty));
        var unplannedQty = facts.Sum(Unplanned);
        var otd = totalQty > 0 ? onTrackQty * 100m / totalQty : 0;
        var near = r.Weeks.Take(4).ToList();
        var nearCap = near.Sum(w => w.CapacitySah); var nearLoad = near.Sum(w => w.LoadSah);
        var util4 = nearCap > 0 ? nearLoad / nearCap * 100 : 0;
        var last7 = r.Days.Where(d => d.Date >= d7).ToList();
        var effAct = last7.Count > 0 ? last7.Average(d => d.ActualEff) : 0; var effPlan = last7.Count > 0 ? last7.Average(d => d.PlannedEff) : 0;
        var critOverdue = overdue.Count(o => o.Critical);

        string Tone(decimal v, decimal good, decimal warn) => v >= good ? "ok" : v >= warn ? "warn" : "bad";
        r.Kpis = new()
        {
            new("book", "Order book", totalQty.ToString("N0"), $"pcs across {facts.Count:N0} active orders", "", "/Orders"),
            new("otd", "On-time outlook", $"{otd:0}%", $"{atRiskQty:N0} pcs late · {unplannedQty:N0} unplanned", Tone(otd, 90, 75), "#exposure"),
            new("util", "Capacity used · 4 wks", $"{util4:0}%", $"{Math.Max(0, nearCap - nearLoad):N0} SAH free to sell", util4 > 105 ? "bad" : util4 >= 80 ? "ok" : util4 >= 60 ? "warn" : "bad", "#capacity"),
            new("eff", "Sewing efficiency · 7d", $"{effAct:0.0}%", $"plan {effPlan:0.0}% · gap {effAct - effPlan:+0.0;-0.0;0} pts", effPlan == 0 ? "" : Tone(effAct / effPlan * 100, 95, 85), "#efficiency"),
            new("tna", "Critical TnA overdue", critOverdue.ToString("N0"), $"{overdue.Count:N0} steps overdue · {r.PendingApprovals} approvals waiting", critOverdue == 0 ? "ok" : critOverdue <= 5 ? "warn" : "bad", "/Tna/Updates"),
        };

        // health score: weighted blend of delivery, utilisation, efficiency and TnA discipline (0-100)
        var sOtd = Math.Clamp(otd, 0, 100);
        var sUtil = util4 <= 0 ? 0 : util4 > 100 ? Math.Max(0, 100 - (util4 - 100) * 3) : Math.Min(100, util4 / 0.9m);
        var sEff = effPlan > 0 ? Math.Clamp(effAct / effPlan * 100, 0, 100) : 70;
        var sTna = factIds.Count == 0 ? 100 : Math.Clamp(100 - critOverdue * 100m / Math.Max(1, factIds.Count) * 2, 0, 100);
        r.HealthScore = (int)Math.Round(sOtd * .4m + sUtil * .25m + sEff * .2m + sTna * .15m);

        // ---------------------------------------------------------------- decisions needed (ranked)
        var dec = r.Decisions;
        foreach (var w in r.Weeks.Where(w => w.CapacitySah > 0 && w.Util > 100))
            dec.Add(new(3, "bad", $"Week of {D(w.Start)} is overloaded ({w.Util:0}%)",
                $"{w.LoadSah - w.CapacitySah:N0} SAH above capacity. Approve overtime, subcontract, or move orders to a lighter week.", "Open High Level Board", "/Board/High"));
        var late = facts.Where(x => x.Planned > 0 && x.LateDays > 0).OrderByDescending(x => x.LateDays).ToList();
        if (late.Count > 0)
            dec.Add(new(3, "bad", $"{late.Count} orders will miss delivery ({atRiskQty:N0} pcs)",
                $"Worst: {late[0].Key} by {late[0].LateDays} days. Decide: add lines, split to another factory, or negotiate a new ship date with {late[0].Buyer}.", "Review late orders", "/Dashboards/Planner#panel-2"));
        var unalloc = facts.Where(x => !x.Allocated && x.Delivery is { } d && d <= today.AddDays(45)).ToList();
        if (unalloc.Count > 0)
            dec.Add(new(3, "bad", $"{unalloc.Count} orders ship within 45 days with no factory",
                $"{unalloc.Sum(x => x.Qty):N0} pcs are not allocated. Allocate them now or the delivery date cannot be protected.", "Allocate orders", "/Orders"));
        if (shortMaterial.Count > 0)
            dec.Add(new(2, "warn", $"{shortMaterial.Count} orders start sewing in 14 days without full material",
                $"e.g. {startingSoon[shortMaterial[0]].Key}. Chase suppliers or swap the line sequence before lines stand idle.", "See orders", "/Orders/Details/" + shortMaterial[0]));
        if (critOverdue > 0)
            dec.Add(new(critOverdue > 5 ? 3 : 2, critOverdue > 5 ? "bad" : "warn", $"{critOverdue} critical TnA steps are overdue",
                $"Critical-path delays push the ex-factory date. Most overdue stage: {r.Stages.OrderByDescending(s => s.Critical).First().Stage}.", "Open TnA Updates", "/Tna/Updates"));
        if (r.PendingApprovals > 0)
            dec.Add(new(2, "warn", $"{r.PendingApprovals} target-date change requests are waiting for you",
                "Teams cannot re-plan until these are approved or rejected.", "Decide approvals", "/Tna/Approvals"));
        foreach (var f in r.Factories.Where(f => f.Lines > 0 && f.Util < 70 && f.SpareSah > 0))
            dec.Add(new(2, "warn", $"{f.Name} has spare capacity ({f.Util:0}% loaded)",
                $"{f.SpareSah:N0} SAH free over the next 4 weeks. Bring forward orders, or tell sales there is room to book.", "Open Line Level Board", "/Board"));
        if (effPlan > 0 && effAct < effPlan * 0.9m)
            dec.Add(new(2, "warn", $"Efficiency is {effPlan - effAct:0.0} pts below plan this week",
                "Lines are producing less than planned; the plan will keep slipping. Check line balancing, absenteeism and learning curves.", "See analytics", "/Analytics"));
        if (unplannedQty > 0)
            dec.Add(new(1, "info", $"{unplannedQty:N0} pcs are allocated but not yet planned",
                "Put them on the board to see real delivery dates.", "Plan orders", "/Dashboards/Planner#panel-3"));
        if (dec.Count == 0)
            dec.Add(new(0, "ok", "No decisions needed right now", "Deliveries, capacity and TnA are all within tolerance.", "View analytics", "/Analytics"));
        r.Decisions = dec.OrderByDescending(x => x.Severity).ToList();
        return r;
    }

    private static string Split(string s) => System.Text.RegularExpressions.Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");

    /// <summary>Available minutes per line per day at 100% — same rules as the KPI report: line calendar override, else shift pattern / Sunday off, minus holidays.</summary>
    private async Task<Dictionary<(Guid, DateOnly), decimal>> AvailableMinutesAsync(List<Line> lines, DateOnly from, DateOnly to)
    {
        var fIds = lines.Select(l => l.FactoryId).Distinct().ToList(); var lineIds = lines.Select(l => l.Id).ToList();
        var patterns = await _db.ShiftPatterns.Where(p => fIds.Contains(p.FactoryId)).ToListAsync();
        var hol = (await _db.Holidays.Where(h => fIds.Contains(h.FactoryId) && h.Date >= from && h.Date <= to).Select(h => new { h.FactoryId, h.Date }).ToListAsync())
            .Select(h => (h.FactoryId, h.Date)).ToHashSet();
        var over = (await _db.LineCalendars.Where(c => c.Date >= from && c.Date <= to && lineIds.Contains(c.LineId)).ToListAsync())
            .GroupBy(c => (c.LineId, c.Date)).ToDictionary(g => g.Key, g => g.First());
        var res = new Dictionary<(Guid, DateOnly), decimal>();
        foreach (var l in lines)
        {
            var rows = patterns.Where(p => p.FactoryId == l.FactoryId).ToList();
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                if (over.TryGetValue((l.Id, d), out var o)) { res[(l.Id, d)] = o.IsWorkingDay ? o.Hours * o.Operators * 60 : 0; continue; }
                var row = rows.FirstOrDefault(p => p.Weekday == d.DayOfWeek);
                var working = rows.Count > 0 ? row != null && row.Hours > 0 : d.DayOfWeek != DayOfWeek.Sunday;
                res[(l.Id, d)] = working && !hol.Contains((l.FactoryId, d)) ? (row?.Hours > 0 ? row.Hours : l.DefaultHours) * l.DefaultOperators * 60 : 0;
            }
        }
        return res;
    }
}
