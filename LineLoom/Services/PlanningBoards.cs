using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

/// <summary>Order issue (strip colour) and TnA issue (strip border) of a strip on the Line Level Board, plus its symbols.</summary>
public record StripFlags(string Issue, string Tna, int LateDays, bool LearningCurve, bool OplClosed, DateOnly? Pcd, bool BeforePcd, string? Progress);

// Read side of the Line Level / High Level boards (prototype update of 26-11-2026): issue colours, factory load row,
// line calendar marks, search, export, sync, and the high-level capacity blocks with their drill-down.
public partial class PlanningService
{
    public static readonly (string Key, string Label, string Bg, string? Fg)[] Issues =
    {
        ("updated", "Order items updated", "#b91c1c", "#fff"), ("delayed", "Delayed", "#fca5a5", null), ("another", "Planned late on another strip", "#a5f3fc", null),
        ("notna", "TnA not assigned", "#ddd6fe", null), ("early", "Early", "#bfdbfe", null), ("ontime", "On time", "#f4f4f5", null),
    };
    public static readonly (string Key, string Label, string Color)[] TnaIssues = { ("major", "Major delayed", "#ef4444"), ("slight", "Slight delay", "#facc15"), ("none", "No TnA delay", "#94a3b8") };

    /// <summary>Floor name of each line: the nearest Floor-level org node above the line's node.</summary>
    private async Task<Dictionary<Guid, string>> FloorsAsync(IEnumerable<Line> lines)
    {
        var fIds = lines.Select(l => l.FactoryId).Distinct().ToList();
        var nodes = (await _db.OrgNodes.Where(n => fIds.Contains(n.FactoryId)).ToListAsync()).ToDictionary(n => n.Id);
        string Floor(Guid? id)
        {
            for (var guard = 0; id is { } i && nodes.TryGetValue(i, out var n) && guard < 10; guard++, id = n.ParentId)
                if (n.Level == OrgLevel.Floor) return n.Name;
            return "No floor";
        }
        return lines.ToDictionary(l => l.Id, l => Floor(l.OrgNodeId));
    }

    private sealed record StripRow(Guid Id, Guid LineId, Guid OplId, DateOnly StartDate, DateOnly EndDate, int Qty, string? Note, int Version, Guid OrderId, string OrderKey,
        string Style, string Po, string Buyer, Guid BuyerId, DateOnly Delivery, Guid FactoryId, bool OplClosed, decimal? EfficiencyOverride, decimal? OverridingFactor,
        Guid? LearningCurveId, Guid? OplCurveId, Guid ProductTypeId, string ProductType, OrderType Type, bool ItemsUpdated, bool HasTna);

    private IQueryable<StripRow> StripRows(IQueryable<Strip> q) => q.Select(s => new StripRow(s.Id, s.LineId, s.OplId, s.StartDate, s.EndDate, s.Qty, s.Note, s.Version,
        s.Opl!.OrderId, s.Opl.Order!.OrderKey, s.Opl.Order.Style, s.Opl.Order.BuyerPo, s.Opl.Order.Buyer!.Name, s.Opl.Order.BuyerId, s.Opl.DeliveryDate, s.Opl.OrderSplit!.FactoryId,
        s.Opl.Status == OplStatus.Closed, s.EfficiencyOverride, s.OverridingFactor, s.LearningCurveId, s.Opl.LearningCurveId, s.Opl.ProductTypeId, s.Opl.ProductType!.Name,
        s.Opl.Order.TypeOfOrder, s.Opl.Order.ItemsUpdated, s.Opl.Order.TnaSteps.Any()));

    /// <summary>Issue colour, TnA border and symbols for the given strips (needs the whole schedule of their OPLs and their orders' TnA).</summary>
    private async Task<Dictionary<Guid, StripFlags>> FlagsAsync(List<StripRow> strips, AccountConfig cfg)
    {
        var today = Clock.Today;
        var oplIds = strips.Select(s => s.OplId).Distinct().ToList();
        var orderIds = strips.Select(s => s.OrderId).Distinct().ToList();
        var lateOpls = (await _db.Strips.Where(s => oplIds.Contains(s.OplId)).Select(s => new { s.OplId, s.EndDate, s.Opl!.DeliveryDate }).ToListAsync())
            .Where(s => PlanningRules.MissesDeliveryByDays(s.EndDate, s.DeliveryDate, cfg.SewingEndBufferDays) > 0).Select(s => s.OplId).ToHashSet();
        var open = await _db.TnaSteps.Where(s => orderIds.Contains(s.OrderId) && s.Status != StepStatus.Done)
            .Select(s => new { s.OrderId, s.TargetDate, s.ExpectedDate, Anchor = s.TemplateStep!.LibraryStep!.Anchor }).ToListAsync();
        var tna = open.Where(s => s.TargetDate < today).GroupBy(s => s.OrderId)
            .ToDictionary(g => g.Key, g => g.Max(s => today.DayNumber - s.TargetDate.DayNumber) > cfg.TnaSlightMajorDays ? "major" : "slight");
        var pcd = open.Where(s => s.Anchor == "PCD").GroupBy(s => s.OrderId).ToDictionary(g => g.Key, g => g.Min(s => s.ExpectedDate ?? s.TargetDate));
        var produced = await _db.ProducedQtys.Where(p => orderIds.Contains(p.Opl!.OrderId)).GroupBy(p => p.Opl!.OrderId).Select(g => new { g.Key, Qty = g.Sum(x => x.Qty) }).ToDictionaryAsync(x => x.Key, x => x.Qty);
        var orderQty = await _db.OrderPoLines.Where(p => orderIds.Contains(p.OrderId)).GroupBy(p => p.OrderId).Select(g => new { g.Key, Qty = g.Sum(x => x.OrderQty) }).ToDictionaryAsync(x => x.Key, x => x.Qty);
        return strips.ToDictionary(s => s.Id, s =>
        {
            var late = PlanningRules.MissesDeliveryByDays(s.EndDate, s.Delivery, cfg.SewingEndBufferDays);
            var issue = s.ItemsUpdated ? "updated" : late > 0 ? "delayed" : lateOpls.Contains(s.OplId) ? "another"
                : !s.HasTna ? "notna" : s.EndDate <= s.Delivery.AddDays(-cfg.SewingEndBufferDays - cfg.EarlyOnTimeDays) ? "early" : "ontime";
            var p = pcd.TryGetValue(s.OrderId, out var pd) ? pd : (DateOnly?)null;
            var made = produced.GetValueOrDefault(s.OrderId);
            return new StripFlags(issue, tna.GetValueOrDefault(s.OrderId, "none"), late, (s.LearningCurveId ?? s.OplCurveId) != null, s.OplClosed, p, p != null && s.StartDate < p,
                made <= 0 ? null : made >= orderQty.GetValueOrDefault(s.OrderId, int.MaxValue) ? "done" : "partial");
        });
    }

    public async Task<object> GetBoardAsync(IReadOnlyCollection<Guid> factoryIds, DateOnly from, int days, int page, int pageSize = 50, IReadOnlyCollection<Guid>? lineIds = null)
    {
        days = Math.Clamp(days, 7, 150);
        var to = from.AddDays(days - 1);
        var allowed = await AllowedFactoryIdsAsync();
        var fIds = factoryIds.Count == 0 ? allowed : factoryIds.Where(allowed.Contains).ToList();
        var cfg = await _db.AccountConfigs.FirstAsync();
        var allLines = await _db.Lines.Where(l => fIds.Contains(l.FactoryId) && l.IsActive).Include(l => l.Factory).OrderBy(l => l.Factory!.Name).ThenBy(l => l.Code).ToListAsync();
        var floors = await FloorsAsync(allLines);
        var shown = lineIds is { Count: > 0 } ? allLines.Where(l => lineIds.Contains(l.Id)).ToList() : allLines;
        var total = shown.Count;
        pageSize = pageSize is 20 or 50 or 100 ? pageSize : 50;
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var lines = shown.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var pageLineIds = lines.Select(l => l.Id).ToList();
        var today = Clock.Today;

        var strips = await StripRows(_db.Strips.Where(s => pageLineIds.Contains(s.LineId) && s.EndDate >= from && s.StartDate <= to)).ToListAsync();
        var flags = await FlagsAsync(strips, cfg);
        var stripCount = await _db.Strips.Where(s => pageLineIds.Contains(s.LineId)).GroupBy(s => s.LineId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);

        // factory row: daily load (qty × SMV) ÷ capacity at default efficiency, over all of the factory's lines
        var shownFactories = lines.Select(l => l.FactoryId).Distinct().ToList();
        var facLines = allLines.Where(l => shownFactories.Contains(l.FactoryId)).Select(l => l.Id).ToList();
        var dayLoad = await _db.StripDays.Where(d => facLines.Contains(d.Strip!.LineId) && d.Date >= from && d.Date <= to)
            .Select(d => new { d.Date, d.Strip!.LineId, d.PlannedQty, d.Strip.OplId }).ToListAsync();
        var ctx = await BuildContextAsync(facLines, dayLoad.Select(d => d.OplId).Concat(strips.Select(s => s.OplId)));
        var facRow = shownFactories.ToDictionary(fid => fid, fid => Enumerable.Range(0, days).Select(i =>
        {
            var d = from.AddDays(i);
            var cap = ctx.Lines.Values.Where(l => l.FactoryId == fid).Sum(l => PlanEngine.AvailableMinutes(ctx, l, d)) * ctx.Factories[fid].DefaultEfficiency / 100m;
            var load = dayLoad.Where(x => x.Date == d && ctx.Lines.TryGetValue(x.LineId, out var li) && li.FactoryId == fid).Sum(x => x.PlannedQty * ctx.Opls[x.OplId].Smv);
            return new { cap = Math.Round(cap), load = Math.Round(load), pct = cap > 0 ? Math.Round(load / cap * 100) : (decimal?)null };
        }).ToList());

        var lastRecal = await _db.BackgroundTasks.Where(t => t.Action == "RECALIBRATE" && t.Status == JobStatus.Succeeded).OrderByDescending(t => t.CompletedAt).Select(t => t.CompletedAt).FirstOrDefaultAsync();
        var lastSync = await _db.BackgroundTasks.Where(t => t.Action == "REFRESH_BOARD").OrderByDescending(t => t.CompletedAt).Select(t => t.CompletedAt).FirstOrDefaultAsync();
        var factories = await _db.Factories.Where(f => allowed.Contains(f.Id)).Include(f => f.Cluster).OrderBy(f => f.Name).ToListAsync();
        var orgLines = await _db.Lines.Where(l => allowed.Contains(l.FactoryId) && l.IsActive).OrderBy(l => l.Code).ToListAsync();
        var orgFloors = await FloorsAsync(orgLines);

        return new
        {
            from, to, days, page, pageSize, total, today, buffer = cfg.SewingEndBufferDays, earlyDays = cfg.EarlyOnTimeDays, lastRecalibrated = lastRecal, lastSync,
            factories = factories.Select(f => new { f.Id, f.Name }),
            // Org hierarchy for the filter: factory › floor › line
            org = factories.Select(f => new
            {
                value = f.Id.ToString(), label = (f.Cluster != null ? f.Cluster.Name + " · " : "") + f.Name,
                children = orgLines.Where(l => l.FactoryId == f.Id).GroupBy(l => orgFloors[l.Id]).Select(g => new { value = $"{f.Id}|{g.Key}", label = g.Key,
                    children = g.Select(l => new { value = l.Id.ToString(), label = l.Name }) }),
            }),
            issues = Issues.Select(i => new { key = i.Key, label = i.Label, bg = i.Bg, fg = i.Fg }),
            tnaIssues = TnaIssues.Select(i => new { key = i.Key, label = i.Label, color = i.Color }),
            factoryLoad = facRow,
            lines = lines.Select(l => new
            {
                l.Id, l.Code, l.Name, l.FactoryId, FactoryName = l.Factory!.Name, floor = floors[l.Id], l.DefaultOperators, l.DefaultHours, l.Version,
                stripCount = stripCount.GetValueOrDefault(l.Id),
                working = Enumerable.Range(0, days).Select(i => PlanEngine.IsWorkingDay(ctx, ctx.Lines[l.Id], from.AddDays(i)) ? 1 : 0).ToArray(),
                // line calendar marks: reduced hours / overtime, and the operator dot (more / fewer / none)
                cal = Enumerable.Range(0, days).Select(i =>
                {
                    if (!ctx.Overrides.TryGetValue((l.Id, from.AddDays(i)), out var o)) return null;
                    var hrs = o.Hours > 0 && o.Hours < l.DefaultHours ? "reduced" : o.Hours > l.DefaultHours ? "ot" : null;
                    var dot = o.Operators <= 0 ? "zero" : o.Operators > l.DefaultOperators ? "inc" : o.Operators < l.DefaultOperators ? "dec" : null;
                    return hrs is null && dot is null ? null : new { hrs, dot, o.Hours, o.Operators };
                }).ToArray(),
                strips = strips.Where(s => s.LineId == l.Id).OrderBy(s => s.StartDate).Select(s =>
                {
                    var f = flags[s.Id];
                    return new
                    {
                        s.Id, s.OplId, s.OrderId, s.OrderKey, s.Style, s.Po, s.Buyer, s.BuyerId, s.Qty, s.Note, s.Delivery, s.FactoryId, s.ProductType, s.ProductTypeId,
                        type = s.Type.ToString().ToUpperInvariant(), start = s.StartDate, end = s.EndDate, late = f.LateDays, inProduction = s.StartDate <= today, oplClosed = s.OplClosed,
                        s.EfficiencyOverride, s.OverridingFactor, s.LearningCurveId, issue = f.Issue, tna = f.Tna, lc = f.LearningCurve, pcd = f.Pcd, beforePcd = f.BeforePcd, progress = f.Progress,
                    };
                }).ToList(),
            }).ToList(),
        };
    }

    /// <summary>Line Level Board search: strips anywhere on the plan (factories in scope) by order id, style, PO or buyer.</summary>
    public async Task<object> SearchStripsAsync(string field, string q)
    {
        q = (q ?? "").Trim(); if (q == "") return Array.Empty<object>();
        var allowed = await AllowedFactoryIdsAsync();
        var s = _db.Strips.Where(x => allowed.Contains(x.Line!.FactoryId));
        s = field switch
        {
            "style" => s.Where(x => x.Opl!.Order!.Style.Contains(q)),
            "po" => s.Where(x => x.Opl!.Order!.BuyerPo.Contains(q)),
            "buyer" => s.Where(x => x.Opl!.Order!.Buyer!.Name.Contains(q)),
            _ => s.Where(x => x.Opl!.Order!.OrderKey.Contains(q)),
        };
        return await s.OrderBy(x => x.StartDate).Take(30).Select(x => new { x.Id, x.LineId, lineName = x.Line!.Name, factoryId = x.Line.FactoryId, factoryName = x.Line.Factory!.Name,
            orderKey = x.Opl!.Order!.OrderKey, x.Qty, start = x.StartDate, end = x.EndDate }).ToListAsync();
    }

    public record BoardExportFilter(string? Order, List<Guid>? Buyer, List<string>? Style, List<string>? Otype, List<string>? Po, DateOnly? DelFrom, DateOnly? DelTo, List<string>? Tna, List<string>? Issue);

    /// <summary>"⇪ Export" on the Line Level Board: every strip of the selected factories / lines that passes the board filter.</summary>
    public async Task<byte[]> ExportBoardAsync(IReadOnlyCollection<Guid> factoryIds, IReadOnlyCollection<Guid> lineIds, BoardExportFilter f)
    {
        var allowed = await AllowedFactoryIdsAsync();
        var fIds = factoryIds.Count == 0 ? allowed : factoryIds.Where(allowed.Contains).ToList();
        var cfg = await _db.AccountConfigs.FirstAsync();
        var q = _db.Strips.Where(s => fIds.Contains(s.Line!.FactoryId) && s.Line.IsActive);
        if (lineIds.Count > 0) q = q.Where(s => lineIds.Contains(s.LineId));
        var rows = await StripRows(q).ToListAsync();
        var flags = await FlagsAsync(rows, cfg);
        var lines = await _db.Lines.Where(l => fIds.Contains(l.FactoryId)).Include(l => l.Factory).ToDictionaryAsync(l => l.Id);
        bool Pass(StripRow s) => (string.IsNullOrWhiteSpace(f.Order) || s.OrderKey.Contains(f.Order.Trim(), StringComparison.OrdinalIgnoreCase))
            && (f.Buyer is not { Count: > 0 } || f.Buyer.Contains(s.BuyerId)) && (f.Style is not { Count: > 0 } || f.Style.Contains(s.Style))
            && (f.Otype is not { Count: > 0 } || f.Otype.Contains(s.Type.ToString().ToUpperInvariant())) && (f.Po is not { Count: > 0 } || f.Po.Contains(s.Po))
            && (f.DelFrom == null || s.Delivery >= f.DelFrom) && (f.DelTo == null || s.Delivery <= f.DelTo)
            && (f.Tna is not { Count: > 0 } || f.Tna.Contains(flags[s.Id].Tna)) && (f.Issue is not { Count: > 0 } || f.Issue.Contains(flags[s.Id].Issue));
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Sheet1");
        var head = new[] { "Factory", "Line", "Order Id", "Buyer", "Style", "PO", "Product type", "Strip qty", "Start", "End", "Delivery", "Days late", "Order issue", "TnA issue" };
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Range(1, 1, 1, head.Length).Style.Font.Bold = true;
        var r = 2;
        foreach (var s in rows.Where(Pass).OrderBy(s => lines[s.LineId].Factory!.Name).ThenBy(s => lines[s.LineId].Code).ThenBy(s => s.StartDate))
        {
            var fl = flags[s.Id]; var l = lines[s.LineId];
            object?[] v = { l.Factory!.Name, l.Name, s.OrderKey, s.Buyer, s.Style, s.Po, s.ProductType, s.Qty, s.StartDate.ToString("dd-MM-yyyy"), s.EndDate.ToString("dd-MM-yyyy"),
                s.Delivery.ToString("dd-MM-yyyy"), fl.LateDays, Issues.First(i => i.Key == fl.Issue).Label, TnaIssues.First(i => i.Key == fl.Tna).Label };
            for (var i = 0; i < v.Length; i++) ws.Cell(r, i + 1).Value = v[i] switch { int n => n, var o => o?.ToString() ?? "" };
            r++;
        }
        ws.Columns().AdjustToContents(1, Math.Min(r, 200));
        using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }

    /// <summary>"Sync" on the Line Level Board: acknowledge orders whose items changed (their strips stop showing red) and record the refresh time.</summary>
    public async Task<int> SyncBoardAsync()
    {
        var allowed = await AllowedFactoryIdsAsync();
        var orders = await _db.Orders.Where(o => o.ItemsUpdated && o.Splits.Any(s => allowed.Contains(s.FactoryId))).ToListAsync();
        foreach (var o in orders) o.ItemsUpdated = false;
        var now = DateTime.UtcNow;
        _db.BackgroundTasks.Add(new BackgroundTask { Name = "On-Board Actions Refresh", Action = "REFRESH_BOARD", StartedAt = now, CompletedAt = now, Status = JobStatus.Succeeded,
            ResultJson = System.Text.Json.JsonSerializer.Serialize(new { acknowledged = orders.Count }) });
        _audit.Record("Board", null, "Board synced", "PLAN", $"{orders.Count} updated orders acknowledged");
        await _db.SaveChangesAsync();
        return orders.Count;
    }

    // ------------------------------------------------------------------ High Level Board
    private async Task<(PlanContext Ctx, List<ScheduledStrip> Scheduled, Dictionary<Guid, (string Key, Guid OrderId)> StripOrder)> LoadRangeAsync(IReadOnlyCollection<Guid> lineIds, DateOnly from, DateOnly to)
    {
        var strips = await _db.Strips.Where(s => lineIds.Contains(s.LineId) && s.EndDate >= from && s.StartDate <= to).Include(s => s.Days.Where(d => d.Date >= from && d.Date <= to))
            .Include(s => s.Opl).ThenInclude(o => o!.Order).AsSplitQuery().ToListAsync();
        var ctx = await BuildContextAsync(lineIds, strips.Select(s => s.OplId));
        var scheduled = strips.Select(s => new ScheduledStrip(new PlanStrip(s.Id, s.OplId, s.LineId, s.StartDate, s.Qty), s.StartDate, s.EndDate,
            s.Days.Select(d => new EngineDay(d.Date, d.PlannedQty, d.PlannedEffPct, 0)).ToList())).ToList();
        return (ctx, scheduled, strips.ToDictionary(s => s.Id, s => (s.Opl!.Order!.OrderKey, s.Opl.OrderId)));
    }

    /// <summary>PB-13: factory › floor › line capacity blocks per week (8) or month (6); colours: under / uniform / over / highly over / no capacity.</summary>
    public async Task<object> GetHighLevelAsync(DateOnly from, string view, IReadOnlyCollection<Guid> clusterIds, IReadOnlyCollection<Guid> factoryIds)
    {
        var monthly = view == "Monthly";
        var cols = monthly
            ? Enumerable.Range(0, 6).Select(i => { var m = new DateOnly(from.Year, from.Month, 1).AddMonths(i); var n = DateTime.DaysInMonth(m.Year, m.Month); return (From: m, Days: n, Label: m.ToString("MMM yyyy"), Sub: $"{n} days"); }).ToList()
            : Enumerable.Range(0, 8).Select(i => { var w = PlanEngine.Monday(from).AddDays(i * 7); return (From: w, Days: 7, Label: $"Week of {w:dd-MM}", Sub: $"{w:dd-MM} – {w.AddDays(6):dd-MM}"); }).ToList();
        var start = cols[0].From; var end = cols[^1].From.AddDays(cols[^1].Days - 1);
        var allowed = await AllowedFactoryIdsAsync();
        var allFactories = await _db.Factories.Where(f => allowed.Contains(f.Id)).Include(f => f.Cluster).OrderBy(f => f.Name).ToListAsync();
        var factories = allFactories.Where(f => (clusterIds.Count == 0 || (f.ClusterId is { } c && clusterIds.Contains(c))) && (factoryIds.Count == 0 || factoryIds.Contains(f.Id))).ToList();
        var fIds = factories.Select(f => f.Id).ToList();
        var lines = await _db.Lines.Where(l => fIds.Contains(l.FactoryId) && l.IsActive).OrderBy(l => l.Code).ToListAsync();
        var floors = await FloorsAsync(lines);
        var (ctx, scheduled, _) = await LoadRangeAsync(lines.Select(l => l.Id).ToList(), start, end);
        var cfg = await _db.AccountConfigs.FirstAsync();
        object Cell(Guid fid, (DateOnly From, int Days, string Label, string Sub) c, IReadOnlyCollection<Guid>? only = null)
        {
            if (!ctx.Factories.ContainsKey(fid)) return new { capacity = 0m, load = 0m, utilisation = 0m, status = "none" };
            var r = PlanEngine.RangeLoad(ctx, scheduled, fid, c.From, c.Days, only);
            return new { capacity = r.Capacity, load = r.Load, utilisation = r.Utilisation, status = PlanEngine.LoadClass(r.Capacity, r.Load, cfg.HlOverloadHours) };
        }
        var lastRefresh = await _db.BackgroundTasks.Where(t => t.Action == "REFRESH_HL").OrderByDescending(t => t.CompletedAt).Select(t => t.CompletedAt).FirstOrDefaultAsync();
        // "Needs refresh" once the plan, capacity or orders changed after the last refresh
        var changed = lastRefresh == null || await _db.AuditLogs.AnyAsync(a => a.At > lastRefresh && (a.ActionType == "PLAN" || a.ActionType == "CAPACITY" || a.Entity == "Order" || a.Entity == "Strip"));
        return new
        {
            from = start, view = monthly ? "Monthly" : "Weekly", overloadHours = cfg.HlOverloadHours, lastRefresh, needsRefresh = changed, today = Clock.Today,
            columns = cols.Select(c => new { from = c.From, days = c.Days, label = c.Label, sub = c.Sub }),
            clusters = allFactories.Where(f => f.Cluster != null).Select(f => new { f.Cluster!.Id, f.Cluster.Name }).DistinctBy(c => c.Id).OrderBy(c => c.Name),
            allFactories = allFactories.Select(f => new { f.Id, f.Name }),
            factories = factories.Select(f => new
            {
                f.Id, f.Name, cluster = f.Cluster?.Name, lineCount = lines.Count(l => l.FactoryId == f.Id),
                cells = cols.Select(c => Cell(f.Id, c)).ToList(),
                floors = lines.Where(l => l.FactoryId == f.Id).GroupBy(l => floors[l.Id]).Select(g => new
                {
                    name = g.Key, lineIds = g.Select(l => l.Id), cells = cols.Select(c => Cell(f.Id, c, g.Select(l => l.Id).ToList())).ToList(),
                    lines = g.Select(l => new { l.Id, l.Name, cells = cols.Select(c => Cell(f.Id, c, new[] { l.Id })).ToList() }),
                }),
            }),
        };
    }

    /// <summary>Click on a High Level Board block: the factory capacity for one week — orders loading it (weekly) or the line × day grid (daily).</summary>
    public async Task<object> GetCapacityDetailAsync(Guid factoryId, IReadOnlyCollection<Guid> lineIds, DateOnly from)
    {
        if (!(await AllowedFactoryIdsAsync()).Contains(factoryId)) throw PlanException.NotFound("Factory");
        from = PlanEngine.Monday(from); var to = from.AddDays(6);
        var lines = await _db.Lines.Where(l => l.FactoryId == factoryId && l.IsActive && (lineIds.Count == 0 || lineIds.Contains(l.Id))).OrderBy(l => l.Code).ToListAsync();
        var floors = await FloorsAsync(lines);
        var ids = lines.Select(l => l.Id).ToList();
        var (ctx, scheduled, stripOrder) = await LoadRangeAsync(ids, from, to);
        var cfg = await _db.AccountConfigs.FirstAsync();
        var total = ctx.Factories.ContainsKey(factoryId) ? PlanEngine.RangeLoad(ctx, scheduled, factoryId, from, 7, ids) : (0m, 0m, 0m);
        var orderIds = stripOrder.Values.Select(v => v.OrderId).Distinct().ToList();
        var orders = await _db.Orders.Where(o => orderIds.Contains(o.Id)).Select(o => new { o.Id, o.OrderKey, Buyer = o.Buyer!.Name, o.Style, o.BuyerPo, o.Color,
            ProductType = o.Products.Select(p => p.ProductType!.Name).FirstOrDefault(), Smv = o.Products.Select(p => p.Smv).FirstOrDefault(), Qty = o.PoLines.Sum(p => p.OrderQty) }).ToDictionaryAsync(o => o.Id);
        var byOrder = scheduled.SelectMany(s => s.Days.Where(d => d.Date >= from && d.Date <= to).Select(d => (s, d)))
            .GroupBy(x => stripOrder[x.s.Strip.Id].OrderId)
            .Select(g => new { o = orders[g.Key], qty = g.Sum(x => x.d.Qty), min = g.Sum(x => x.d.Qty * ctx.Opls[x.s.Strip.OplId].Smv), strip = g.First().s.Strip.Id })
            .OrderByDescending(x => x.min).ToList();
        var days = Enumerable.Range(0, 7).Select(i => from.AddDays(i)).ToList();
        decimal Cap(Guid lid, DateOnly d) => PlanEngine.AvailableMinutes(ctx, ctx.Lines[lid], d) * ctx.Factories[factoryId].DefaultEfficiency / 100m;
        var dayThreshold = cfg.HlOverloadHours / 7m;
        return new
        {
            from, to, capacity = total.Item1, load = total.Item2, utilisation = total.Item3,
            orders = byOrder.Select(x => new { x.o.Id, x.o.OrderKey, x.o.Buyer, x.o.Style, po = x.o.BuyerPo, x.o.ProductType, x.o.Smv, x.o.Color, orderQty = x.o.Qty, x.qty,
                sah = Math.Round(x.min / 60m, 2), pct = total.Item1 > 0 ? Math.Round(x.min / total.Item1 * 100, 2) : 0, stripId = x.strip }),
            days,
            lines = lines.Select(l => new
            {
                l.Id, l.Name, floor = floors[l.Id],
                days = days.Select(d =>
                {
                    var items = scheduled.Where(s => s.Strip.LineId == l.Id).SelectMany(s => s.Days.Where(x => x.Date == d && x.Qty > 0).Select(x => new { orderKey = stripOrder[s.Strip.Id].Key, qty = x.Qty, stripId = s.Strip.Id, min = x.Qty * ctx.Opls[s.Strip.OplId].Smv })).ToList();
                    var cap = ctx.Factories.ContainsKey(factoryId) ? Cap(l.Id, d) : 0; var load = items.Sum(i => i.min);
                    return new { date = d, cap = Math.Round(cap), load = Math.Round(load), status = PlanEngine.LoadClass(cap, load, dayThreshold), items = items.Select(i => new { i.orderKey, i.qty, i.stripId }) };
                }),
            }),
        };
    }

    /// <summary>This week's planned load ÷ capacity (default efficiency) across the user's factories, in % — the Planner dashboard tile.</summary>
    public async Task<decimal> WeekUtilisationAsync()
    {
        var allowed = await AllowedFactoryIdsAsync();
        var lines = await _db.Lines.Where(l => allowed.Contains(l.FactoryId) && l.IsActive).Select(l => l.Id).ToListAsync();
        if (lines.Count == 0) return 0;
        var from = PlanEngine.Monday(Clock.Today);
        var (ctx, scheduled, _) = await LoadRangeAsync(lines, from, from.AddDays(6));
        decimal cap = 0, load = 0;
        foreach (var fid in ctx.Factories.Keys) { var r = PlanEngine.RangeLoad(ctx, scheduled, fid, from, 7); cap += r.Capacity; load += r.Load; }
        return cap > 0 ? Math.Round(load / cap * 100, 1) : 0;
    }

    /// <summary>"↻ Refresh" on the High Level Board: records the refresh time (the board is always computed from the current plan).</summary>
    public async Task RefreshHighLevelAsync()
    {
        var now = DateTime.UtcNow;
        _db.BackgroundTasks.Add(new BackgroundTask { Name = "High Level Board Refresh", Action = "REFRESH_HL", StartedAt = now, CompletedAt = now, Status = JobStatus.Succeeded });
        await _db.SaveChangesAsync();
    }
}
