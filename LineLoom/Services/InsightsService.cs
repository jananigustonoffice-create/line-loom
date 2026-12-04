using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

/// <summary>G-08: the same role / factory / buyer scoping the screens use, for services that build dashboards, reports and copilot answers.</summary>
public class ScopeService
{
    private readonly ICurrentUser _user;
    public ScopeService(ICurrentUser user) => _user = user;
    public bool All => _user.Has("*");

    public IQueryable<OrderHeader> Orders(LineLoomDbContext db)
    {
        var q = db.Orders.AsQueryable();
        if (All) return q;
        var buyers = _user.BuyerIds; var factories = _user.FactoryIds;
        if (buyers.Length == 0 && factories.Length == 0) return q.Where(o => false);   // nothing assigned on the employee record = nothing visible (G-08)
        if (buyers.Length > 0) q = q.Where(o => buyers.Contains(o.BuyerId));
        if (factories.Length > 0) q = q.Where(o => !o.Splits.Any() || o.Splits.Any(s => factories.Contains(s.FactoryId)));
        return q;
    }

    public IQueryable<Factory> Factories(LineLoomDbContext db) => All ? db.Factories : db.Factories.Where(f => _user.FactoryIds.Contains(f.Id));
}

public record OrderFact(Guid Id, string Key, string Buyer, Guid BuyerId, string Style, string Po, string? Season, string Color, int Qty, int Planned, int Produced,
    DateOnly? Delivery, DateOnly? OrderDate, DateOnly? Psd, DateOnly? Ped, int LateDays, bool Allocated, bool HasTna, int TnaOpen,
    int? TnaNo = null, string Factories = "", DateOnly? TargetPcd = null)
{
    /// <summary>Order TnA ID shown on the dashboards (OTN-000123), or -- when no TnA is assigned.</summary>
    public string TnaId => TnaNo is { } n ? $"OTN-{n:D6}" : "--";
}

/// <param name="Factory">a factory id, or "none" = not allocated to any factory.</param>
public record DashFilter(Guid? Buyer, string? Style, string? Po, string? Factory = null, string? Season = null, DateOnly? From = null, DateOnly? To = null)
{
    public int Count => new object?[] { Buyer, Style, Po, Factory, Season, From, To }.Count(v => v is string s ? !string.IsNullOrWhiteSpace(s) : v != null);
}
/// <param name="ActUrl">optional action link shown in the last column ("Update", "Fix on board", "Plan").</param>
/// <param name="CellUrls">optional link per cell (e.g. a count that opens the list behind it).</param>
public record DashRow(Guid? OrderId, string[] Cells, int LinkCol = 0, string? ActUrl = null, string? ActText = null, string?[]? CellUrls = null);
/// <summary>A clickable KPI tile on the Planner / Merchandiser dashboards. Tone: ok / warn / bad / "".</summary>
public record DashKpi(string Label, string Value, string Sub, string Tone, string Url);
public record DashPanel(string Title, string[] Columns, List<DashRow> Rows, string? Link = null, string? LinkText = null);
public record OverdueStep(Guid OrderId, string Step, DateOnly Target, bool Critical);

public class InsightsService
{
    private readonly LineLoomDbContext _db;
    private readonly ScopeService _scope;
    public InsightsService(LineLoomDbContext db, ScopeService scope) { _db = db; _scope = scope; }

    private static string D(DateOnly? d) => d is null ? "--" : d.Value.ToString("dd-MM-yyyy");

    /// <summary>One row per active order with its plan facts (planned qty, PSD / PED, days late against delivery − buffer).</summary>
    public async Task<List<OrderFact>> OrderFactsAsync(DashFilter? f = null, OrderStatus status = OrderStatus.Active)
    {
        var q = _scope.Orders(_db).Where(o => o.Status == status);
        if (f?.Buyer != null) q = q.Where(o => o.BuyerId == f.Buyer);
        if (!string.IsNullOrWhiteSpace(f?.Style)) q = q.Where(o => o.Style.Contains(f!.Style!));
        if (!string.IsNullOrWhiteSpace(f?.Po)) q = q.Where(o => o.BuyerPo.Contains(f!.Po!));
        if (!string.IsNullOrWhiteSpace(f?.Season)) q = q.Where(o => o.Season == f!.Season);
        if (f?.Factory == "none") q = q.Where(o => !o.Splits.Any());
        else if (Guid.TryParse(f?.Factory, out var fid)) q = q.Where(o => o.Splits.Any(s => s.FactoryId == fid));
        if (f?.From != null) q = q.Where(o => o.PoLines.Min(p => p.DeliveryDate) >= f.From);
        if (f?.To != null) q = q.Where(o => o.PoLines.Min(p => p.DeliveryDate) <= f.To);
        var orders = await q.Include(o => o.Buyer).Include(o => o.PoLines).Select(o => new
        {
            o.Id, o.OrderKey, Buyer = o.Buyer!.Name, o.BuyerId, o.Style, o.BuyerPo, o.Season, o.Color,
            Qty = o.PoLines.Sum(p => (int?)p.OrderQty) ?? 0,
            Delivery = o.PoLines.Min(p => (DateOnly?)p.DeliveryDate), OrderDate = o.PoLines.Min(p => p.OrderDate),
            Allocated = o.Splits.Any(), HasTna = o.TnaSteps.Any(), TnaOpen = o.TnaSteps.Count(s => s.Status != StepStatus.Done), o.TnaNo,
            Factories = o.Splits.Select(s => s.Factory!.Name).ToList(),
            TargetPcd = o.TnaSteps.Where(s => s.TemplateStep!.LibraryStep!.Anchor == "PCD").Min(s => (DateOnly?)s.TargetDate),
        }).OrderBy(o => o.OrderKey).ToListAsync();
        var ids = orders.Select(o => o.Id).ToList();
        var strips = await _db.Strips.Where(s => ids.Contains(s.Opl!.OrderId)).Select(s => new { s.Opl!.OrderId, s.Qty, s.StartDate, s.EndDate }).ToListAsync();
        var produced = await _db.ProducedQtys.Where(p => ids.Contains(p.Opl!.OrderId)).GroupBy(p => p.Opl!.OrderId).Select(g => new { g.Key, Qty = g.Sum(x => x.Qty) }).ToListAsync();
        var buffer = (await _db.AccountConfigs.FirstAsync()).SewingEndBufferDays;
        return orders.Select(o =>
        {
            var st = strips.Where(s => s.OrderId == o.Id).ToList();
            DateOnly? ped = st.Count == 0 ? null : st.Max(s => s.EndDate);
            return new OrderFact(o.Id, o.OrderKey, o.Buyer, o.BuyerId, o.Style, o.BuyerPo, o.Season, o.Color, o.Qty, st.Sum(s => s.Qty), produced.FirstOrDefault(p => p.Key == o.Id)?.Qty ?? 0,
                o.Delivery, o.OrderDate, st.Count == 0 ? null : st.Min(s => s.StartDate), ped,
                ped is { } e && o.Delivery is { } d ? PlanningRules.MissesDeliveryByDays(e, d, buffer) : 0, o.Allocated, o.HasTna, o.TnaOpen,
                o.TnaNo, string.Join(", ", o.Factories.Distinct().OrderBy(n => n)), o.TargetPcd);
        }).ToList();
    }

    /// <summary>Buyer / style / PO combinations of the user's active orders: a light query for the dashboards' search suggestions.</summary>
    public async Task<List<(Guid Buyer, string Style, string Po)>> CombosAsync()
        => (await _scope.Orders(_db).Where(o => o.Status == OrderStatus.Active).Select(o => new { o.BuyerId, o.Style, o.BuyerPo }).Distinct().ToListAsync())
            .Select(x => (x.BuyerId, x.Style, x.BuyerPo)).ToList();

    // ------------------------------------------------------------------ GH-01 Planner dashboard
    /// <param name="utilisation">this week's capacity utilisation % across the user's factories (from the plan engine), for the KPI tile.</param>
    public async Task<(List<DashPanel> Panels, List<DashKpi> Kpis)> PlannerAsync(DashFilter f, decimal utilisation)
    {
        var facts = await OrderFactsAsync(f);
        var ids = facts.Select(x => x.Id).ToList();
        var pending = await _db.TnaSteps.Where(s => ids.Contains(s.OrderId) && s.Status != StepStatus.Done && s.ExpectedDate == null
            && (s.TemplateStep!.LibraryStep!.Anchor == "PCD" || s.TemplateStep.LibraryStep.Anchor == "PED")).Select(s => s.OrderId).Distinct().ToListAsync();
        // where to fix a late order / plan an unplanned one on the Line Level Board
        var lateIds = facts.Where(x => x.Planned > 0 && x.LateDays > 0).Select(x => x.Id).ToList();
        var buffer = (await _db.AccountConfigs.FirstAsync()).SewingEndBufferDays;
        var lateStrip = (await _db.Strips.Where(s => lateIds.Contains(s.Opl!.OrderId)).Select(s => new { s.Opl!.OrderId, s.Id, s.StartDate, s.EndDate, s.Opl.DeliveryDate, s.Line!.FactoryId }).ToListAsync())
            .GroupBy(s => s.OrderId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => PlanningRules.MissesDeliveryByDays(s.EndDate, s.DeliveryDate, buffer)).First());
        var splitFac = (await _db.OrderSplits.Where(s => ids.Contains(s.OrderId)).Select(s => new { s.OrderId, s.FactoryId }).ToListAsync()).GroupBy(s => s.OrderId).ToDictionary(g => g.Key, g => g.First().FactoryId);
        string? Fix(Guid id) => lateStrip.TryGetValue(id, out var s) ? $"/Board?factory={s.FactoryId}&date={s.StartDate.AddDays(-3):yyyy-MM-dd}&strip={s.Id}" : null;
        var panels = new List<DashPanel>
        {
            new("Actual PCD and PED expected date is not updated", new[] { "Order", "Buyer", "Style", "PO", "Order qty", "Delivery" },
                facts.Where(x => pending.Contains(x.Id)).Select(x => new DashRow(x.Id, new[] { x.Key, x.Buyer, x.Style, x.Po, x.Qty.ToString("N0"), D(x.Delivery) }, 0,
                    $"/Tna/Updates?order={Uri.EscapeDataString(x.Key)}&tab=Upcoming", "Update")).ToList(), "/Tna/Updates?tab=Upcoming", "Open TnA Updates →"),
            new("Factory and TnA assignment summary", new[] { "Buyer", "Total orders", "Unassigned TnA", "Unassigned factory" },
                facts.GroupBy(x => x.Buyer).OrderBy(g => g.Key).Select(g =>
                {
                    int tna = g.Count(x => !x.HasTna), fac = g.Count(x => !x.Allocated);
                    return new DashRow(null, new[] { g.Key, g.Count().ToString(), tna.ToString(), fac.ToString() }, -1, null, null,
                        new[] { null, null, tna > 0 ? "/Tna/Templates" : null, fac > 0 ? $"/Orders?Buyer={g.First().BuyerId}&Allocation=none" : null });
                }).ToList(), "/Orders", "Open Orders →"),
            new("Not meeting the first delivery", new[] { "Order", "Buyer", "Style", "Delivery", "Sewing end", "Status" },
                facts.Where(x => x.Planned > 0 && x.LateDays > 0).OrderByDescending(x => x.LateDays).Select(x => new DashRow(x.Id, new[] { x.Key, x.Buyer, x.Style, D(x.Delivery), D(x.Ped), $"{x.LateDays} days late" }, 0,
                    Fix(x.Id), "Fix on board")).ToList(), "/Board", "Open Line Level Board →"),
            new("Orders not completely planned", new[] { "Order", "Buyer", "Order qty", "Planned", "Unplanned" },
                facts.Where(x => x.Allocated && x.Planned < x.Qty).Select(x => new DashRow(x.Id, new[] { x.Key, x.Buyer, x.Qty.ToString("N0"), x.Planned.ToString("N0"), (x.Qty - x.Planned).ToString("N0") }, 0,
                    splitFac.TryGetValue(x.Id, out var fid) ? $"/Board?factory={fid}" : "/Board", "Plan")).ToList(), "/Board", "Open Line Level Board →"),
        };
        var today = Clock.Today;
        var overdueSteps = await _db.TnaSteps.CountAsync(s => ids.Contains(s.OrderId) && s.Status != StepStatus.Done && s.TargetDate < today);
        int noFac = facts.Count(x => !x.Allocated), notPlanned = panels[3].Rows.Count, late = panels[2].Rows.Count;
        static string Tone(int n, string bad = "warn") => n > 0 ? bad : "ok";
        var kpis = new List<DashKpi>
        {
            new("Active orders", facts.Count.ToString("N0"), $"{facts.Sum(x => x.Qty):N0} pcs", "", "/Orders"),
            new("Not allocated to a factory", noFac.ToString("N0"), "Allocate in Orders", Tone(noFac), "/Orders?Allocation=none"),
            new("Not completely planned", notPlanned.ToString("N0"), "Line Level Board", Tone(notPlanned), "/Board"),
            new("Missing first delivery", late.ToString("N0"), "Line Level Board", Tone(late, "bad"), "/Board"),
            new("Overdue TnA steps", overdueSteps.ToString("N0"), "TnA Updates", Tone(overdueSteps, "bad"), "/Tna/Updates?tab=Overdue"),
            new("Utilisation this week", $"{utilisation:0}%", "High Level Board", utilisation > 100 ? "bad" : utilisation >= 75 ? "ok" : "warn", "/Board/High"),
        };
        return (panels, kpis);
    }

    // ------------------------------------------------------------------ GH-02 Merchandiser dashboard
    public async Task<(List<DashPanel> Panels, List<DashKpi> Kpis)> MerchandiserAsync(DashFilter f)
    {
        var facts = await OrderFactsAsync(f);
        var byId = facts.ToDictionary(x => x.Id);
        var today = Clock.Today;
        var idList = byId.Keys.ToList();
        var overdue = await _db.TnaSteps.Where(s => idList.Contains(s.OrderId) && s.Status != StepStatus.Done && s.TargetDate < today)
            .OrderBy(s => s.TargetDate).Select(s => new OverdueStep(s.OrderId, s.TemplateStep!.LibraryStep!.Name, s.TargetDate, s.TemplateStep.Critical)).ToListAsync();
        DashRow StepRow(OverdueStep s) { var o = byId[s.OrderId]; return new DashRow(o.Id, new[] { o.Key, o.Buyer, o.Style, s.Step, D(s.Target) }, 0, $"/Tna/Updates?tab=Overdue&order={Uri.EscapeDataString(o.Key)}", "Update"); }
        var stepCounts = (await _db.TnaSteps.Where(s => idList.Contains(s.OrderId)).GroupBy(s => s.OrderId).Select(g => new { g.Key, N = g.Count(), Done = g.Count(x => x.Status == StepStatus.Done) }).ToListAsync())
            .ToDictionary(x => x.Key);
        var soon = await _db.TnaSteps.Where(s => idList.Contains(s.OrderId) && s.Status != StepStatus.Done && s.TargetDate >= today && s.TargetDate <= today.AddDays(7))
            .OrderBy(s => s.TargetDate).Select(s => new { s.OrderId, Step = s.TemplateStep!.LibraryStep!.Name, Team = s.ResponsibleTeam!.Name, s.TargetDate }).ToListAsync();
        var panels = new List<DashPanel>
        {
            new("Orders for which TnA is in progress / not started", new[] { "Order", "Buyer", "Style", "Order date", "Delivery", "Steps done", "Status" },
                facts.Where(x => x.HasTna && x.TnaOpen > 0).Select(x =>
                {
                    var c = stepCounts.GetValueOrDefault(x.Id);
                    return new DashRow(x.Id, new[] { x.Key, x.Buyer, x.Style, D(x.OrderDate), D(x.Delivery), $"{c?.Done ?? 0} / {c?.N ?? 0}", (c?.Done ?? 0) > 0 ? "In progress" : "Not started" });
                }).ToList(), "/Tna/Board", "Open TnA Board →"),
            new("Overdue TnA critical step", new[] { "Order", "Buyer", "Style", "Step", "Target" }, overdue.Where(s => s.Critical).Select(s => StepRow(s)).ToList(), "/Tna/Updates?tab=Overdue&critical=true", "Open TnA Updates →"),
            new("Overdue TnA step", new[] { "Order", "Buyer", "Style", "Step", "Target" }, overdue.Select(s => StepRow(s)).ToList(), "/Tna/Updates?tab=Overdue", "Open TnA Updates →"),
            new("Orders without a TnA", new[] { "Order", "Buyer", "Style", "Order date", "Delivery" },
                facts.Where(x => !x.HasTna).Select(x => new DashRow(x.Id, new[] { x.Key, x.Buyer, x.Style, D(x.OrderDate), D(x.Delivery) })).ToList(), "/Tna/Templates", "Assign a TnA →"),
            new("TnA steps due in the next 7 days", new[] { "Order", "Buyer", "Step", "Team", "Target" },
                soon.Select(s => { var o = byId[s.OrderId]; return new DashRow(o.Id, new[] { o.Key, o.Buyer, s.Step, s.Team ?? "--", D(s.TargetDate) }, 0, $"/Tna/Updates?tab=Upcoming&order={Uri.EscapeDataString(o.Key)}", "Update"); }).ToList(),
                "/Tna/Updates?tab=Upcoming", "Open TnA Updates →"),
        };
        var pendingApprovals = await _db.ApprovalRequests.CountAsync(a => a.Status == ApprovalStatus.Pending && idList.Contains(a.TnaStep!.OrderId));
        int crit = overdue.Count(s => s.Critical), noTna = facts.Count(x => !x.HasTna);
        static string Tone(int n, string bad = "warn") => n > 0 ? bad : "ok";
        var kpis = new List<DashKpi>
        {
            new("TnA in progress / not started", panels[0].Rows.Count.ToString("N0"), "TnA Board", "", "/Tna/Board"),
            new("Overdue critical steps", crit.ToString("N0"), "TnA Updates", Tone(crit, "bad"), "/Tna/Updates?tab=Overdue&critical=true"),
            new("Overdue steps", overdue.Count.ToString("N0"), "TnA Updates", Tone(overdue.Count), "/Tna/Updates?tab=Overdue"),
            new("Due in next 7 days", soon.Count.ToString("N0"), "TnA Updates", "", "/Tna/Updates?tab=Upcoming"),
            new("Orders without a TnA", noTna.ToString("N0"), "TnA Templates", Tone(noTna), "/Tna/Templates"),
            new("Pending approvals", pendingApprovals.ToString("N0"), "Approvals", Tone(pendingApprovals), "/Tna/Approvals"),
        };
        return (panels, kpis);
    }

}
