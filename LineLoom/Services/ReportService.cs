using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

public record ReportFilter(Guid? Factory = null, Guid? Buyer = null, DateOnly? From = null, DateOnly? To = null, Guid? Order = null, string? Style = null,
    string? Po = null, string? Color = null, Guid? ProductType = null, Guid? Step = null, string? Status = null, DateOnly? SnapshotDate = null);
public record ReportResult(string[] Columns, List<string[]> Rows, string? Notice = null);
public record LineKpi(Guid LineId, string Factory, string Line, int Planned, int Actual, decimal PlannedSah, decimal ActualSah, decimal AvailMin);
public record KpiResult(DateOnly Date, int Planned, int Actual, decimal PlannedSah, decimal ActualSah, decimal PlannedEff, decimal ActualEff, List<LineKpi> Lines, DateTime UpdatedAt);

/// <summary>OU-01…OU-06, OU-08: reports with filters (on screen or Excel), nightly line-loading snapshots, and in-house KPIs.</summary>
public class ReportService
{
    public static readonly (string Name, string Type)[] Reports =
    {
        ("Line Loading", "Daily"), ("TnA Status", "Report/Download"), ("OTL Specific TnA Status Report", "Report/Download"),
        ("Line Loading Snapshot", "Daily"), ("Order Book Report", "Daily"),
    };

    private readonly LineLoomDbContext _db;
    private readonly ScopeService _scope;
    private readonly InsightsService _insights;
    public ReportService(LineLoomDbContext db, ScopeService scope, InsightsService insights) { _db = db; _scope = scope; _insights = insights; }

    private static string D(DateOnly? d) => d is null ? "" : d.Value.ToString("dd-MM-yyyy");

    public async Task<ReportResult> RunAsync(string report, ReportFilter f)
    {
        var today = Clock.Today;
        switch (report)
        {
            case "Line Loading": return await LineLoadingAsync(f.From ?? today, f.To ?? today.AddDays(13), f);
            case "Line Loading Snapshot": return await SnapshotAsync(f.SnapshotDate ?? today, f);
            case "Order Book Report": return await OrderBookAsync(f);
            case "TnA Status": return await TnaStatusAsync(f, null);
            case "OTL Specific TnA Status Report":
                return f.Order is null ? new ReportResult(Array.Empty<string>(), new(), "Choose an order to see its TnA status.") : await TnaStatusAsync(f, f.Order);
            default: return new ReportResult(Array.Empty<string>(), new(), "Unknown report.");
               
        }
    }


    private async Task<Dictionary<(Guid Order, Guid Product), decimal>> SmvAsync(IEnumerable<Guid> orderIds)
    {
        var ids = orderIds.Distinct().ToList();
        return (await _db.OrderProducts.Where(p => ids.Contains(p.OrderId)).ToListAsync()).ToDictionary(p => (p.OrderId, p.ProductTypeId), p => p.Smv);
    }

    // ------------------------------------------------------------------ OU-02 line loading
    private async Task<ReportResult> LineLoadingAsync(DateOnly from, DateOnly to, ReportFilter f)
    {
        var factories = await _scope.Factories(_db).Select(x => x.Id).ToListAsync();
        var q = _db.StripDays.Where(d => d.Date >= from && d.Date <= to && factories.Contains(d.Strip!.Line!.FactoryId));
        if (f.Factory != null) q = q.Where(d => d.Strip!.Line!.FactoryId == f.Factory);
        if (f.Buyer != null) q = q.Where(d => d.Strip!.Opl!.Order!.BuyerId == f.Buyer);
        var rows = await q.Select(d => new
        {
            d.Date, Factory = d.Strip!.Line!.Factory!.Code, Line = d.Strip.Line.Name, Order = d.Strip.Opl!.Order!.OrderKey, Buyer = d.Strip.Opl.Order.Buyer!.Name, d.Strip.Opl.Order.Style,
            d.PlannedQty, d.PlannedEffPct, OrderId = d.Strip.Opl.OrderId, Product = d.Strip.Opl.ProductTypeId,
        }).OrderBy(d => d.Date).ThenBy(d => d.Line).ToListAsync();
        var smv = await SmvAsync(rows.Select(r => r.OrderId));
        return new ReportResult(new[] { "Date", "Factory", "Line", "Order", "Buyer", "Style", "Planned qty", "Efficiency %", "SAH" },
            rows.Select(r => new[] { D(r.Date), r.Factory, r.Line, r.Order, r.Buyer, r.Style, r.PlannedQty.ToString(), Math.Round(r.PlannedEffPct).ToString(),
                Math.Round(r.PlannedQty * smv.GetValueOrDefault((r.OrderId, r.Product)) / 60m).ToString() }).ToList());
    }

    // ------------------------------------------------------------------ OU-03 / OU-06 snapshots
    private async Task<ReportResult> SnapshotAsync(DateOnly snap, ReportFilter f)
    {
        var factories = await _scope.Factories(_db).Select(x => x.Id).ToListAsync();
        if (!await _db.LineLoadingSnapshots.AnyAsync(s => s.SnapshotDate == snap))
            return new ReportResult(new[] { "Snapshot date", "Date", "Factory", "Line", "Order", "Buyer", "Style", "PO", "Color", "Planned qty" }, new(),
                $"No snapshot was taken on {D(snap)}. Snapshots are stored every night; a planner can also take one now.");
        var q = _db.LineLoadingSnapshots.Where(s => s.SnapshotDate == snap);
        var lines = _db.Lines.Where(l => factories.Contains(l.FactoryId));
        var rows = await (from s in q join l in lines on s.LineId equals l.Id join o in _db.Opls on s.OplId equals o.Id
                          select new { s.Date, Factory = l.Factory!.Code, Line = l.Name, o.Order!.OrderKey, Buyer = o.Order.Buyer!.Name, o.Order.Style, Po = o.Order.BuyerPo, o.Order.Color, o.Order.BuyerId, o.ProductTypeId, s.PlannedQty, l.FactoryId })
            .ToListAsync();
        rows = rows.Where(r => (f.Factory == null || r.FactoryId == f.Factory) && (f.Buyer == null || r.BuyerId == f.Buyer) && (f.ProductType == null || r.ProductTypeId == f.ProductType)
            && (string.IsNullOrWhiteSpace(f.Style) || r.Style.Contains(f.Style, StringComparison.OrdinalIgnoreCase)) && (string.IsNullOrWhiteSpace(f.Po) || r.Po.Contains(f.Po, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(f.Color) || r.Color.Contains(f.Color, StringComparison.OrdinalIgnoreCase))).OrderBy(r => r.Date).ThenBy(r => r.Line).ToList();
        return new ReportResult(new[] { "Snapshot date", "Date", "Factory", "Line", "Order", "Buyer", "Style", "PO", "Color", "Planned qty" },
            rows.Select(r => new[] { D(snap), D(r.Date), r.Factory, r.Line, r.OrderKey, r.Buyer, r.Style, r.Po, r.Color, r.PlannedQty.ToString() }).ToList());
    }

    /// <summary>OU-06: store the line loading as it is now so a past day can be reported exactly as it was. Idempotent per date.</summary>
    public async Task<int> TakeSnapshotAsync(Guid? tenantId = null)
    {
        var today = Clock.Today;

        var from = today.AddDays(-14);
        var q = _db.StripDays.AsQueryable();

        
        if (tenantId != null) q = _db.StripDays.IgnoreQueryFilters().Where(d => d.TenantId == tenantId);
        var days = await q.Where(d => d.Date >= from).Select(d => new { d.TenantId, d.Strip!.LineId, d.Strip.OplId, d.Date, d.PlannedQty }).ToListAsync();
        var old = tenantId != null ? _db.LineLoadingSnapshots.IgnoreQueryFilters().Where(s => s.SnapshotDate == today && s.TenantId == tenantId) : _db.LineLoadingSnapshots.Where(s => s.SnapshotDate == today);
        await old.ExecuteDeleteAsync();
        foreach (var d in days)
            _db.LineLoadingSnapshots.Add(new LineLoadingSnapshot { TenantId = d.TenantId, SnapshotDate = today, LineId = d.LineId, OplId = d.OplId, Date = d.Date, PlannedQty = d.PlannedQty });
        _db.BackgroundTasks.Add(new BackgroundTask { TenantId = days.FirstOrDefault()?.TenantId ?? tenantId ?? Guid.Empty, Name = "Line loading snapshot", Action = "SNAPSHOT", StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow, Status = JobStatus.Succeeded, ResultJson = System.Text.Json.JsonSerializer.Serialize(new { rows = days.Count, snapshot = today }) });
        await _db.SaveChangesAsync();
        return days.Count;
    }

    // ------------------------------------------------------------------ OU-04 order book
    private async Task<ReportResult> OrderBookAsync(ReportFilter f)
    {
        var facts = await _insights.OrderFactsAsync(new DashFilter(f.Buyer, f.Style, f.Po));
        var ids = facts.Select(x => x.Id).ToList();
        var details = await _db.Orders.Where(o => ids.Contains(o.Id)).Select(o => new
        {
            o.Id, Products = o.Products.Select(p => new { p.ProductTypeId, Name = p.ProductType!.Name, p.Smv }).ToList(),
            Factories = o.Splits.Select(s => s.Factory!.Name).ToList(),
        }).ToListAsync();
        var q = facts.Where(x => string.IsNullOrWhiteSpace(f.Color) || x.Color.Contains(f.Color, StringComparison.OrdinalIgnoreCase));
        if (f.ProductType != null) { var ok = details.Where(d => d.Products.Any(p => p.ProductTypeId == f.ProductType)).Select(d => d.Id).ToHashSet(); q = q.Where(x => ok.Contains(x.Id)); }
        return new ReportResult(new[] { "Order", "Buyer", "Style", "Season", "PO", "Color", "Product", "SMV", "Order qty", "Planned qty", "Produced qty", "Delivery", "Factory" },
            q.Select(x => { var d = details.First(y => y.Id == x.Id); return new[] { x.Key, x.Buyer, x.Style, x.Season ?? "", x.Po, x.Color, string.Join(", ", d.Products.Select(p => p.Name)),
                string.Join(", ", d.Products.Select(p => p.Smv.ToString("0.##"))), x.Qty.ToString(), x.Planned.ToString(), x.Produced.ToString(), D(x.Delivery), string.Join(" / ", d.Factories) }; }).ToList());
    }

    // ------------------------------------------------------------------ OU-05 TnA status
    private async Task<ReportResult> TnaStatusAsync(ReportFilter f, Guid? orderId)
    {
        var orderIds = _scope.Orders(_db).Select(o => o.Id);
        var q = _db.TnaSteps.Where(s => orderIds.Contains(s.OrderId));
        if (orderId != null) q = q.Where(s => s.OrderId == orderId);
        if (f.Buyer != null) q = q.Where(s => s.Order!.BuyerId == f.Buyer);
        if (f.Factory != null) q = q.Where(s => s.Order!.Splits.Any(x => x.FactoryId == f.Factory));
        if (f.Step != null) q = q.Where(s => s.TemplateStep!.LibraryStepId == f.Step);
        if (Enum.TryParse<StepStatus>(f.Status, out var st)) q = q.Where(s => s.Status == st);
        if (f.From != null) q = q.Where(s => s.TargetDate >= f.From);
        if (f.To != null) q = q.Where(s => s.TargetDate <= f.To);
        var today = Clock.Today;
        var rows = await q.Select(s => new { Order = s.Order!.OrderKey, Buyer = s.Order.Buyer!.Name, Step = s.TemplateStep!.LibraryStep!.Name, s.TemplateStep.Critical, Team = s.ResponsibleTeam!.Name,
            s.TargetDate, s.ExpectedDate, s.CompletedDate, s.Status, s.Seq }).OrderBy(s => s.Order).ThenBy(s => s.Seq).ToListAsync();
        return new ReportResult(new[] { "Order", "Buyer", "Step", "Critical", "Team", "Target", "Expected", "Completed", "Status", "Bucket" },
            rows.Select(r => new[] { r.Order, r.Buyer, r.Step, r.Critical ? "Yes" : "No", r.Team ?? "", D(r.TargetDate), D(r.ExpectedDate), D(r.CompletedDate), r.Status.ToString(),
                r.Status == StepStatus.Done ? "Done" : TnaRules.Bucket(r.TargetDate, today) }).ToList());
    }

    public static byte[] ToWorkbook(string name, ReportResult r)
    {
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet(name.Length > 31 ? name[..31] : name);
        for (var c = 0; c < r.Columns.Length; c++) { ws.Cell(1, c + 1).Value = r.Columns[c]; ws.Cell(1, c + 1).Style.Font.Bold = true; }
        for (var i = 0; i < r.Rows.Count; i++) for (var c = 0; c < r.Columns.Length; c++)
        {
            var v = r.Rows[i][c];
            if (decimal.TryParse(v, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n) && !v.Contains('-')) ws.Cell(i + 2, c + 1).Value = n; else ws.Cell(i + 2, c + 1).Value = v;
        }
        ws.Columns().AdjustToContents(); using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }

    // ------------------------------------------------------------------ OU-08 KPIs
    public async Task<KpiResult> KpisAsync(DateOnly date, Guid? factoryId)
    {
        var factories = await _scope.Factories(_db).Where(f => factoryId == null || f.Id == factoryId).ToListAsync();
        var fIds = factories.Select(f => f.Id).ToList();
        var lines = await _db.Lines.Where(l => fIds.Contains(l.FactoryId) && l.IsActive).OrderBy(l => l.Factory!.Name).ThenBy(l => l.Code).ToListAsync();
        var lineIds = lines.Select(l => l.Id).ToList();
        var days = await _db.StripDays.Where(d => d.Date == date && lineIds.Contains(d.Strip!.LineId)).Select(d => new { d.Strip!.LineId, d.PlannedQty, d.Strip.Opl!.OrderId, d.Strip.Opl.ProductTypeId, d.PlannedEffPct }).ToListAsync();
        var made = await _db.ProducedQtys.Where(p => p.Date == date && p.Department == "Sewing" && lineIds.Contains(p.LineId)).Select(p => new { p.LineId, p.Qty, p.Opl!.OrderId, p.Opl.ProductTypeId }).ToListAsync();
        var smv = await SmvAsync(days.Select(d => d.OrderId).Concat(made.Select(m => m.OrderId)));
        // available minutes use the engine's capacity rules
        var avail = await AvailableMinutesAsync(lines, date);
        var res = lines.Select(l => new LineKpi(l.Id, factories.First(f => f.Id == l.FactoryId).Code, l.Code,
            days.Where(d => d.LineId == l.Id).Sum(d => d.PlannedQty), made.Where(m => m.LineId == l.Id).Sum(m => m.Qty),
            days.Where(d => d.LineId == l.Id).Sum(d => d.PlannedQty * smv.GetValueOrDefault((d.OrderId, d.ProductTypeId)) / 60m),
            made.Where(m => m.LineId == l.Id).Sum(m => m.Qty * smv.GetValueOrDefault((m.OrderId, m.ProductTypeId)) / 60m),
            avail.GetValueOrDefault(l.Id))).ToList();
        var ps = res.Sum(x => x.PlannedSah); var asah = res.Sum(x => x.ActualSah); var av = res.Sum(x => x.AvailMin);
        return new KpiResult(date, res.Sum(x => x.Planned), res.Sum(x => x.Actual), ps, asah, av > 0 ? ps * 60 / av * 100 : 0, av > 0 ? asah * 60 / av * 100 : 0, res, DateTime.UtcNow);
    }

    private async Task<Dictionary<Guid, decimal>> AvailableMinutesAsync(List<Line> lines, DateOnly date)
    {
        var fIds = lines.Select(l => l.FactoryId).Distinct().ToList(); var lineIds = lines.Select(l => l.Id).ToList();
        var patterns = await _db.ShiftPatterns.Where(p => fIds.Contains(p.FactoryId)).ToListAsync();
        var hol = await _db.Holidays.Where(h => fIds.Contains(h.FactoryId) && h.Date == date).Select(h => h.FactoryId).ToListAsync();
        var over = (await _db.LineCalendars.Where(c => c.Date == date && lineIds.Contains(c.LineId)).ToListAsync()).ToDictionary(c => c.LineId);
        var res = new Dictionary<Guid, decimal>();
        foreach (var l in lines)
        {
            if (over.TryGetValue(l.Id, out var o)) { res[l.Id] = o.IsWorkingDay ? o.Hours * o.Operators * 60 : 0; continue; }
            var rows = patterns.Where(p => p.FactoryId == l.FactoryId).ToList();
            var row = rows.FirstOrDefault(p => p.Weekday == date.DayOfWeek);
            var working = rows.Count > 0 ? row != null && row.Hours > 0 : date.DayOfWeek != DayOfWeek.Sunday;
            res[l.Id] = working && !hol.Contains(l.FactoryId) ? (row?.Hours > 0 ? row.Hours : l.DefaultHours) * l.DefaultOperators * 60 : 0;
        }
        return res;
    }
}
