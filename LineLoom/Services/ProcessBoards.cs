using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

/// <summary>
/// One process board (OR-11): its resources per factory, their daily capacity in pieces, how many days it runs before (−) or after (+)
/// sewing, and the product types it applies to (null = all). Same set-up as the prototype; move to a master table when processes become configurable.
/// </summary>
public record ProcessDef(string Name, string Resource, int PerFactory, int CapacityPcs, int Offset, string[]? ProductTypes, string Color);

public partial class PlanningService
{
    public static readonly ProcessDef[] Processes =
    {
        new("Cutting", "Cutting table", 2, 1800, -2, null, "#fde68a"),
        new("Embroidery", "Embroidery machine", 2, 900, -1, new[] { "Jackets", "T-shirts", "Vests" }, "#fbcfe8"),
        new("Washing", "Washer", 2, 1500, 1, new[] { "Trousers", "Shorts", "Jeans" }, "#a5f3fc"),
        new("Finishing", "Finishing table", 3, 1400, 2, null, "#bbf7d0"),
    };
    public const string SewingColor = "#bfdbfe";

   

    public static ProcessDef Process(string name) => Processes.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw PlanException.NotFound("Process");

    /// <summary>Default resource of a strip: a stable spread over the factory's resources.</summary>
    private static int DefaultResource(Guid stripId, int n) { var h = 0; foreach (var c in stripId.ToString()) h = unchecked(h * 31 + c); return Math.Abs(h % n) + 1; }

    public record ProcItem(string Process, Guid StripId, Guid OrderId, string OrderKey, string Buyer, Guid BuyerId, string ProductType, Guid FactoryId, int ResourceNo, int Qty,
        DateOnly Start, DateOnly End, DateOnly Delivery, int Shift, int Offset, bool Late, List<(DateOnly Date, int Qty)> Days, Guid LineId, DateOnly SewStart, DateOnly SewEnd);

    private sealed record SewRow(Guid Id, Guid LineId, Guid FactoryId, Guid OrderId, string OrderKey, string Buyer, Guid BuyerId, string ProductType, DateOnly Delivery, int Qty, DateOnly Start, DateOnly End);

    /// <summary>Sewing strips in scope overlapping the window (widened so shifted process strips are not cut off), with their daily quantities.</summary>
    private async Task<(List<SewRow> Strips, ILookup<Guid, (DateOnly Date, int Qty)> Days)> SewingAsync(IReadOnlyCollection<Guid> factoryIds, DateOnly from, DateOnly to, IReadOnlyCollection<Guid> buyerIds, string? order)
    {
        var allowed = await AllowedFactoryIdsAsync();
        var fIds = factoryIds.Count == 0 ? allowed : factoryIds.Where(allowed.Contains).ToList();
        DateOnly a = from.AddDays(-60), b = to.AddDays(60);
        var q = _db.Strips.Where(s => fIds.Contains(s.Line!.FactoryId) && s.EndDate >= a && s.StartDate <= b && s.Opl!.Order!.Status == OrderStatus.Active);
        if (buyerIds.Count > 0) q = q.Where(s => buyerIds.Contains(s.Opl!.Order!.BuyerId));
        if (!string.IsNullOrWhiteSpace(order)) q = q.Where(s => s.Opl!.Order!.OrderKey.Contains(order.Trim()));
        var strips = await q.Select(s => new SewRow(s.Id, s.LineId, s.Line!.FactoryId, s.Opl!.OrderId, s.Opl.Order!.OrderKey, s.Opl.Order.Buyer!.Name, s.Opl.Order.BuyerId,
            s.Opl.ProductType!.Name, s.Opl.DeliveryDate, s.Qty, s.StartDate, s.EndDate)).ToListAsync();
        var ids = strips.Select(s => s.Id).ToList();
        var days = (await _db.StripDays.Where(d => ids.Contains(d.StripId) && d.PlannedQty > 0).Select(d => new { d.StripId, d.Date, d.PlannedQty }).ToListAsync())
            .ToLookup(d => d.StripId, d => (d.Date, d.PlannedQty));
        return (strips, days);
    }

    private async Task<List<ProcItem>> ItemsAsync(ProcessDef def, List<SewRow> strips, ILookup<Guid, (DateOnly Date, int Qty)> days)
    {
        var ids = strips.Select(s => s.Id).ToList();
        var ov = await _db.ProcessStripOverrides.Where(o => o.Process == def.Name && ids.Contains(o.StripId)).ToDictionaryAsync(o => o.StripId);
        return strips.Where(s => def.ProductTypes is null || def.ProductTypes.Contains(s.ProductType, StringComparer.OrdinalIgnoreCase)).Select(s =>
        {
            var o = ov.GetValueOrDefault(s.Id);
            var res = o?.ResourceNo is { } r && r >= 1 && r <= def.PerFactory ? r : DefaultResource(s.Id, def.PerFactory);
            var shift = o?.ShiftDays ?? 0;
            var d = days[s.Id].OrderBy(x => x.Date).Select(x => (x.Date.AddDays(def.Offset + shift), x.Qty)).ToList();
            if (d.Count == 0) return null;
            return new ProcItem(def.Name, s.Id, s.OrderId, s.OrderKey, s.Buyer, s.BuyerId, s.ProductType, s.FactoryId, res, s.Qty, d[0].Item1, d[^1].Item1, s.Delivery,
                shift, def.Offset + shift, d[^1].Item1 > s.Delivery, d, s.LineId, s.Start, s.End);
        }).Where(x => x != null).Select(x => x!).ToList();
    }

    private static object ItemJson(ProcItem i) => new
    {
        key = $"{i.Process}|{i.StripId}", process = i.Process, i.StripId, i.OrderId, i.OrderKey, i.Buyer, i.BuyerId, i.ProductType, i.FactoryId, resourceNo = i.ResourceNo,
        i.Qty, start = i.Start, end = i.End, i.Delivery, i.Shift, i.Offset, i.Late, days = i.Days.Select(d => new { date = d.Date, qty = d.Qty }), i.LineId, sewStart = i.SewStart,
    };

    /// <summary>Process planning / capacity board data for one process: resources per factory with daily capacity, and the process strips.</summary>
    public async Task<object> GetProcessBoardAsync(string process, DateOnly from, int days, IReadOnlyCollection<Guid> factoryIds, IReadOnlyCollection<Guid> buyerIds, string? order)
    {
        var def = Process(process);
        days = Math.Clamp(days, 7, 200);
        var to = from.AddDays(days - 1);
        var allowed = await AllowedFactoryIdsAsync();
        var fIds = factoryIds.Count == 0 ? allowed : factoryIds.Where(allowed.Contains).ToList();
        var factories = await _db.Factories.Where(f => fIds.Contains(f.Id)).OrderBy(f => f.Name).ToListAsync();
        var patterns = await _db.ShiftPatterns.Where(p => fIds.Contains(p.FactoryId)).ToListAsync();
        var holidays = (await _db.Holidays.Where(h => fIds.Contains(h.FactoryId) && h.Date >= from && h.Date <= to).ToListAsync()).Select(h => (h.FactoryId, h.Date)).ToHashSet();
        var (sew, sewDays) = await SewingAsync(fIds, from, to, buyerIds, order);
        var items = await ItemsAsync(def, sew, sewDays);
        return new
        {
            process = def.Name, resource = def.Resource, perFactory = def.PerFactory, capacityPcs = def.CapacityPcs, offset = def.Offset, productTypes = def.ProductTypes, color = def.Color,
            from, to, days, today = Clock.Today,
            factories = factories.Select(f =>
            {
                var info = ToFactoryInfo(f, patterns.Where(p => p.FactoryId == f.Id).ToList());
                var cap = Enumerable.Range(0, days).Select(i => { var d = from.AddDays(i); return info.WorkingWeekdays[(int)d.DayOfWeek] && !holidays.Contains((f.Id, d)) ? def.CapacityPcs : 0; }).ToArray();
                return new { f.Id, f.Name, resources = Enumerable.Range(1, def.PerFactory).Select(n => new { no = n, name = $"{def.Resource} {n:00}" }), capacity = cap };
            }),
            items = items.Select(ItemJson),
        };
    }

    /// <summary>Process boards "ORDER VIEW": per planned order, its cutting / embroidery / sewing / washing / finishing bars.</summary>
    public async Task<object> GetProcessOrdersAsync(DateOnly from, int days, IReadOnlyCollection<Guid> factoryIds, IReadOnlyCollection<Guid> buyerIds, string? order, int page, int pageSize = 20)
    {
        days = Math.Clamp(days, 7, 200);
        var to = from.AddDays(days - 1);
        var (sew, sewDays) = await SewingAsync(factoryIds, from, to, buyerIds, order);
        var all = new List<ProcItem>();
        foreach (var def in Processes) all.AddRange(await ItemsAsync(def, sew, sewDays));
        var orders = sew.GroupBy(s => s.OrderId).Select(g => new { g.Key, g.First().OrderKey, g.First().Buyer, Delivery = g.Min(x => x.Delivery), FactoryId = g.First().FactoryId })
            .OrderBy(o => o.Delivery).ThenBy(o => o.OrderKey).ToList();
        var total = orders.Count;
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var shown = orders.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        object Row(string name, string color, IEnumerable<object> bars) => new { process = name, color, bars };
        return new
        {
            from, to, days, today = Clock.Today, page, pageSize, total,
            processes = Processes.Select(p => new { p.Name, p.Color, p.Offset }), sewingColor = SewingColor,
            orders = shown.Select(o => new
            {
                id = o.Key, o.OrderKey, o.Buyer, o.Delivery, o.FactoryId,
                rows = Processes.Where(p => p.Offset < 0).Select(p => Row(p.Name, p.Color, all.Where(i => i.Process == p.Name && i.OrderId == o.Key).Select(ItemJson)))
                    .Append(Row("Sewing", SewingColor, sew.Where(s => s.OrderId == o.Key).Select(s => (object)new { key = s.Id.ToString(), stripId = s.Id, start = s.Start, end = s.End, qty = s.Qty, late = s.End > s.Delivery, s.FactoryId })))
                    .Concat(Processes.Where(p => p.Offset > 0).Select(p => Row(p.Name, p.Color, all.Where(i => i.Process == p.Name && i.OrderId == o.Key).Select(ItemJson)))),
            }),
        };
    }

    /// <summary>Move a process strip to another resource of the same factory and/or shift it by days from where the sewing plan puts it. null = reset to plan.</summary>
    public async Task SetProcessOverrideAsync(string process, Guid stripId, int? resourceNo, int? shiftDays, bool reset)
    {
        var def = Process(process);
        var allowed = await AllowedFactoryIdsAsync();
        var strip = await _db.Strips.Include(s => s.Line).Include(s => s.Opl).ThenInclude(o => o!.Order).FirstOrDefaultAsync(s => s.Id == stripId);
        if (strip is null || !allowed.Contains(strip.Line!.FactoryId)) throw PlanException.NotFound("Strip");
        if (resourceNo is { } r && (r < 1 || r > def.PerFactory)) throw PlanException.Rule("Process strips can only move between resources of the same factory.");
        if (shiftDays is { } sd && Math.Abs(sd) > 365) throw PlanException.Rule("Shift by at most 365 days.");
        var o = await _db.ProcessStripOverrides.FirstOrDefaultAsync(x => x.StripId == stripId && x.Process == def.Name);
        if (reset) { if (o != null) _db.ProcessStripOverrides.Remove(o); }
        else
        {
            if (o is null) { o = new ProcessStripOverride { Process = def.Name, StripId = stripId }; _db.ProcessStripOverrides.Add(o); }
            if (resourceNo != null) o.ResourceNo = resourceNo;
            if (shiftDays != null) o.ShiftDays = shiftDays.Value;
        }
        _audit.Record("ProcessStrip", $"{def.Name}|{stripId}", reset ? "Process strip reset" : "Process strip moved", "PLAN",
            reset ? $"{def.Name} · {strip.Opl!.Order!.OrderKey}: back to plan" : $"{def.Name} · {strip.Opl!.Order!.OrderKey}: {def.Resource} {o!.ResourceNo ?? DefaultResource(stripId, def.PerFactory):00}, shift {o.ShiftDays:+#;-#;0} d", strip.Opl.Order);
        await _db.SaveChangesAsync();
    }
}
