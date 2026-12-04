using ClosedXML.Excel;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class OrderFilter
{
    public string Tab { get; set; } = "Active";
    public Guid? Buyer { get; set; }
    public string? Style { get; set; }
    public string? Season { get; set; }
    public string? Color { get; set; }
    public string? Po { get; set; }
    public Guid? ProductType { get; set; }
    public string? Tna { get; set; }          // none | assigned
    public string? Allocation { get; set; }   // none | allocated
    public DateOnly? DeliveryFrom { get; set; }
    public DateOnly? DeliveryTo { get; set; }
    public string? Type { get; set; }         // Confirmed | Provisional
    public Guid? TnaTemplate { get; set; }    // TN-05: list pre-filtered for an assignment
}

public class OrdersVm
{
    public int[] Tiles { get; set; } = new int[4];   // active, not allocated, no TnA, shipped
    public OrderFilter F { get; set; } = new();
    public PagedResult<OrderHeader> Page { get; set; } = new();
    public Dictionary<Guid, int> Qty { get; set; } = new();
    public Dictionary<Guid, DateOnly?> Delivery { get; set; } = new();
    public List<MasterAttribute> Buyers { get; set; } = new();
    public List<MasterAttribute> ProductTypes { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    public TnaTemplate? Template { get; set; }
    /// <summary>Bulk allocate: the factory table (cluster, operators, lines, location, allocated product types).</summary>
    public List<FactoryRow> FactoryRows { get; set; } = new();
}

public record FactoryRow(Guid Id, string Code, string Name, string? Cluster, int Operators, int Lines, string? Location, List<Guid> ProductTypeIds, List<string> ProductTypes);

public class OrderDetailsVm
{
    public OrderHeader Order { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    public List<Opl> Opls { get; set; } = new();
    public List<TnaTemplate> Templates { get; set; } = new();
    public int StripCount { get; set; }
    public AccountConfig Config { get; set; } = new();
    public List<Guid> CriticalPath { get; set; } = new();
    public Dictionary<Guid, int> Planned { get; set; } = new();     // by OPL
    public Dictionary<Guid, int> Produced { get; set; } = new();    // by OPL
    public List<LineWiseRow> LineWise { get; set; } = new();
    public bool CanPlan { get; set; }
    public ProcessMap? ProcessMap { get; set; }
    public List<LearningCurve> Curves { get; set; } = new();
    public Dictionary<Guid, (DateOnly Psd, DateOnly Ped)> OplDates { get; set; } = new();
    public List<(DateOnly Date, int Qty)> Timeline { get; set; } = new();
    /// <summary>Split dialog data for this order (JSON).</summary>
    public string SplitJson { get; set; } = "{}";
}

public record LineWiseRow(string Factory, string Line, string Opl, int Qty, DateOnly Start, DateOnly End);

public class OrdersController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    private readonly OrderImportService _import;
    private readonly PlanningService _plan;
    public OrdersController(LineLoomDbContext db, AuditService audit, OrderImportService import, PlanningService plan) { _db = db; _audit = audit; _import = import; _plan = plan; }

    private IQueryable<OrderHeader> Filtered(OrderFilter f, TnaTemplate? tpl)
    {
        var q = ScopedOrders(_db).Where(o => o.Status == (f.Tab == "Shipped" ? OrderStatus.Shipped : OrderStatus.Active));
        if (f.Buyer != null) q = q.Where(o => o.BuyerId == f.Buyer);
        if (!string.IsNullOrWhiteSpace(f.Style)) q = q.Where(o => o.Style.Contains(f.Style));
        if (!string.IsNullOrWhiteSpace(f.Season)) q = q.Where(o => o.Season != null && o.Season.Contains(f.Season));
        if (!string.IsNullOrWhiteSpace(f.Color)) q = q.Where(o => o.Color.Contains(f.Color));
        if (!string.IsNullOrWhiteSpace(f.Po)) q = q.Where(o => o.BuyerPo.Contains(f.Po));
        if (f.ProductType != null) q = q.Where(o => o.Products.Any(p => p.ProductTypeId == f.ProductType));
        if (Enum.TryParse<OrderType>(f.Type, out var ty)) q = q.Where(o => o.TypeOfOrder == ty);
        if (f.Tna == "none") q = q.Where(o => !o.TnaSteps.Any()); else if (f.Tna == "assigned") q = q.Where(o => o.TnaSteps.Any());
        if (f.Allocation == "none") q = q.Where(o => !o.Splits.Any()); else if (f.Allocation == "allocated") q = q.Where(o => o.Splits.Any());
        if (f.DeliveryFrom != null) q = q.Where(o => o.PoLines.Any(p => p.DeliveryDate >= f.DeliveryFrom));
        if (f.DeliveryTo != null) q = q.Where(o => o.PoLines.Any(p => p.DeliveryDate <= f.DeliveryTo));
        if (tpl != null)
        {
            if (tpl.FactoryId != null) q = q.Where(o => o.Splits.Any(s => s.FactoryId == tpl.FactoryId));
            if (tpl.BuyerId != null) q = q.Where(o => o.BuyerId == tpl.BuyerId);
        }
        return q;
    }

    public async Task<IActionResult> Index([FromQuery] OrderFilter f, int page = 1, int pageSize = 20)
    {
        var tpl = f.TnaTemplate is null ? null : await _db.TnaTemplates.FirstOrDefaultAsync(t => t.Id == f.TnaTemplate);
        var paged = await Filtered(f, tpl).Include(o => o.Buyer).Include(o => o.Products).ThenInclude(p => p.ProductType)
            .Include(o => o.PoLines).Include(o => o.Splits).Include(o => o.TnaSteps).OrderByDescending(o => o.CreatedAt).ThenBy(o => o.OrderKey).ToPagedAsync(page, pageSize);
        return View(new OrdersVm
        {
            F = f, Page = paged, Template = tpl, Tiles = await TilesAsync(),
            Qty = paged.Items.ToDictionary(o => o.Id, o => o.PoLines.Sum(p => p.OrderQty)),
            Delivery = paged.Items.ToDictionary(o => o.Id, o => o.PoLines.Count == 0 ? (DateOnly?)null : o.PoLines.Min(p => p.DeliveryDate)),
            Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).ToListAsync(),
            ProductTypes = await _db.Attributes.Where(a => a.Type == "PRODUCT_TYPE").OrderBy(a => a.Name).ToListAsync(),
            Factories = await ScopedFactories(_db).OrderBy(x => x.Name).ToListAsync(),
            FactoryRows = (await ScopedFactories(_db).Include(x => x.Cluster).Include(x => x.Lines).Include(x => x.ProductTypes).ThenInclude(p => p.ProductType).OrderBy(x => x.Name).ToListAsync())
                .Select(x => new FactoryRow(x.Id, x.Code, x.Name, x.Cluster?.Name, x.Lines.Where(l => l.IsActive).Sum(l => l.DefaultOperators), x.Lines.Count(l => l.IsActive), x.Location,
                    x.ProductTypes.Select(p => p.ProductTypeId).ToList(), x.ProductTypes.Select(p => p.ProductType?.Name ?? "").OrderBy(n => n).ToList())).ToList(),
        });
    }

    private async Task<int[]> TilesAsync()
    {
        var q = ScopedOrders(_db);
        return new[]
        {
            await q.CountAsync(o => o.Status == OrderStatus.Active),
            await q.CountAsync(o => o.Status == OrderStatus.Active && !o.Splits.Any()),
            await q.CountAsync(o => o.Status == OrderStatus.Active && !o.TnaSteps.Any()),
            await q.CountAsync(o => o.Status == OrderStatus.Shipped),
        };
    }

    // G-12: export respects the current filters (max 50,000 rows, US-006)
    public async Task<IActionResult> Export([FromQuery] OrderFilter f)
    {
        var tpl = f.TnaTemplate is null ? null : await _db.TnaTemplates.FirstOrDefaultAsync(t => t.Id == f.TnaTemplate);
        var rows = await Filtered(f, tpl).Include(o => o.Buyer).Include(o => o.Products).ThenInclude(p => p.ProductType).Include(o => o.PoLines)
            .OrderBy(o => o.OrderKey).Take(50000).ToListAsync();
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Orders");
        var h = new[] { "Order ID", "Buyer", "Style", "Season", "Buyer PO", "Color", "Product type", "SMV", "Order qty", "Delivery date" };
        for (var i = 0; i < h.Length; i++) { ws.Cell(1, i + 1).Value = h[i]; ws.Cell(1, i + 1).Style.Font.Bold = true; }
        var r = 2;
        foreach (var o in rows)
        {
            ws.Cell(r, 1).Value = o.OrderKey; ws.Cell(r, 2).Value = o.Buyer?.Name; ws.Cell(r, 3).Value = o.Style; ws.Cell(r, 4).Value = o.Season; ws.Cell(r, 5).Value = o.BuyerPo; ws.Cell(r, 6).Value = o.Color;
            ws.Cell(r, 7).Value = string.Join(", ", o.Products.Select(p => p.ProductType?.Name)); ws.Cell(r, 8).Value = string.Join(", ", o.Products.Select(p => p.Smv.ToString("0.##")));
            ws.Cell(r, 9).Value = o.PoLines.Sum(p => p.OrderQty); ws.Cell(r, 10).Value = o.PoLines.Count == 0 ? "" : o.PoLines.Min(p => p.DeliveryDate).ToString("dd-MM-yyyy"); r++;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"orders-{DateTime.Today:yyyyMMdd}.xlsx");
    }

    // ---------- OR-02 import ----------
    [RequirePermission(Permissions.OrdersEdit)] public IActionResult Import() => View();
    [RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> ImportTemplate()
        => File(OrderImportService.TemplateWorkbook(
                await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).Select(a => a.Name).ToListAsync(),
                await _db.Attributes.Where(a => a.Type == "PRODUCT_TYPE").OrderBy(a => a.Name).Select(a => a.Name).ToListAsync()),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "sample-orders-template.xlsx");

    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> Import(IFormFile? file)
    {
        if (file is null || file.Length == 0) { this.FailNow("Choose an Excel (.xlsx) file."); return View(); }
        if (file.Length > 10_000_000) { this.FailNow("File is larger than 10 MB."); return View(); }
        if (!Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)) { this.FailNow("Only .xlsx files are supported"); return View(); }
        try
        {
            await using var s = file.OpenReadStream();
            var result = await _import.ImportAsync(s, file.FileName);
            if (result.Success) this.SuccessNow($"Import complete: {result.Created} order(s) created, {result.Updated} updated.");
            else this.FailNow($"Nothing was saved: {result.Errors.Count} row error(s). Fix them and upload again.");
            return View(result);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            this.FailNow("Could not read file. Please use the sample template and save it as .xlsx."); return View();
        }
    }

    // ---------- OR-04..OR-10 details ----------
    public async Task<IActionResult> Details(Guid id)
    {
        var o = await ScopedOrders(_db).Include(x => x.Buyer).Include(x => x.Products).ThenInclude(p => p.ProductType).Include(x => x.PoLines).Include(x => x.Sizes)
            .Include(x => x.Splits).ThenInclude(s => s.Factory).Include(x => x.TnaTemplate)
            .Include(x => x.TnaSteps).ThenInclude(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep)
            .Include(x => x.TnaSteps).ThenInclude(s => s.TemplateStep).ThenInclude(t => t!.Prereqs)
            .Include(x => x.TnaSteps).ThenInclude(s => s.ResponsibleTeam)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (o is null) return NotFound();   // other tenants' / out-of-scope orders look nonexistent (TC-003)
        var strips = await _db.Strips.Where(s => s.Opl!.OrderId == id).Include(s => s.Line).ThenInclude(l => l!.Factory).Include(s => s.Opl).OrderBy(s => s.StartDate).ToListAsync();
        var produced = await _db.ProducedQtys.Where(p => p.Opl!.OrderId == id).GroupBy(p => p.OplId).Select(g => new { g.Key, Qty = g.Sum(x => x.Qty) }).ToListAsync();
        var tplSteps = o.TnaSteps.Select(s => s.TemplateStep).Where(t => t != null).Select(t => t!).ToList();
        return View(new OrderDetailsVm
        {
            Order = o, Factories = await ScopedFactories(_db).OrderBy(f => f.Name).ToListAsync(),
            Opls = await _db.Opls.Include(p => p.OrderSplit).ThenInclude(s => s!.Factory).Include(p => p.ProductType).Where(p => p.OrderId == id).OrderBy(p => p.UserOplId).ToListAsync(),
            Templates = await _db.TnaTemplates.Where(t => t.Status == TemplateStatus.Complete).OrderBy(t => t.Name).ToListAsync(),
            StripCount = await _db.Strips.CountAsync(s => s.Opl!.OrderId == id),
            Config = await _db.AccountConfigs.FirstAsync(),
            CriticalPath = TnaRules.CriticalPath(TnaService.Defs(tplSteps)),
            Planned = strips.GroupBy(s => s.OplId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty)),
            Produced = produced.ToDictionary(x => x.Key, x => x.Qty),
            LineWise = strips.Select(s => new LineWiseRow(s.Line!.Factory!.Name, s.Line.Name, s.Opl!.UserOplId, s.Qty, s.StartDate, s.EndDate)).ToList(),
            CanPlan = Me.Has("*") || Me.Has(Permissions.PlanningEdit),
            ProcessMap = await _db.ProcessMaps.Include(m => m.Steps).FirstOrDefaultAsync(m => m.OrderId == id),
            Curves = await _db.LearningCurves.OrderBy(c => c.Name).ToListAsync(),
            OplDates = strips.GroupBy(s => s.OplId).ToDictionary(g => g.Key, g => (g.Min(x => x.StartDate), g.Max(x => x.EndDate))),
            SplitJson = System.Text.Json.JsonSerializer.Serialize(new { orders = new[] { SplitOrderJson(o, strips.Sum(s => s.Qty)) }, factories = await FactoryJsonAsync() }),
            Timeline = (await _db.StripDays.Where(d => d.Strip!.Opl!.OrderId == id).GroupBy(d => d.Date).Select(g => new { g.Key, Qty = g.Sum(x => x.PlannedQty) }).OrderBy(x => x.Key).ToListAsync()).Select(x => (x.Key, x.Qty)).ToList(),
        });
    }

    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> UpdateProduct(Guid id, Guid productId, decimal smv, int manpower)
    {
        var o = await ScopedOrders(_db).Include(x => x.Products).FirstOrDefaultAsync(x => x.Id == id); if (o is null) return NotFound();
        var p = o.Products.FirstOrDefault(x => x.Id == productId); if (p is null) return NotFound();
        if (smv <= 0 || manpower < 0) { this.Fail("SMV must be greater than 0 and manpower cannot be negative."); return RedirectToAction(nameof(Details), new { id }); }
        var before = new { p.Smv, p.DefaultManpower };
        p.Smv = smv; p.DefaultManpower = manpower;
        if (before.Smv != smv && await _db.Strips.AnyAsync(x => x.Opl!.OrderId == id)) o.ItemsUpdated = true;   // red on the Line Level Board until Sync
        _audit.Record("OrderProduct", p.Id.ToString(), "Changed SMV / manpower", "UPDATE", $"SMV {before.Smv:0.##} → {smv:0.##}, manpower {before.DefaultManpower} → {manpower}", o, before, new { smv, manpower });
        await _db.SaveChangesAsync(); this.Success("Saved. (Strips re-flow automatically once the planning board is live in Release 2.)");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---------- OR-09 allocation / split ----------
    /// <summary>Split dialog input: per order, the factory values (percent or pieces, depending on the mode).</summary>
    public record SplitEntry(Guid FactoryId, decimal Value);
    public record SplitOrder(Guid OrderId, List<SplitEntry> Splits);

    /// <summary>Data for the split dialog: each order's quantities and current allocation, plus the factories in scope.</summary>
    public async Task<IActionResult> SplitData([FromQuery] Guid[] ids)
    {
        var orders = await ScopedOrders(_db).Where(o => ids.Contains(o.Id)).Include(o => o.PoLines).Include(o => o.Products).ThenInclude(p => p.ProductType).Include(o => o.Splits).ToListAsync();
        var planned = await _db.Strips.Where(s => ids.Contains(s.Opl!.OrderId)).GroupBy(s => s.Opl!.OrderId).Select(g => new { g.Key, Qty = g.Sum(x => x.Qty) }).ToListAsync();
        return Json(new
        {
            orders = orders.OrderBy(o => o.OrderKey).Select(o => SplitOrderJson(o, planned.FirstOrDefault(p => p.Key == o.Id)?.Qty ?? 0)),
            factories = await FactoryJsonAsync(),
        });
    }

    public static object SplitOrderJson(OrderHeader o, int planned) => new
    {
        id = o.Id, key = o.OrderKey, productType = string.Join(", ", o.Products.Select(p => p.ProductType?.Name?.ToUpperInvariant())),
        orderQty = o.PoLines.Sum(p => p.OrderQty), shippableQty = o.PoLines.Sum(p => p.ShippableQty), planned,
        splits = o.Splits.Select(s => new { f = s.FactoryId, qty = s.Qty, pct = s.SplitPct }),
    };

    private async Task<object> FactoryJsonAsync()
        => (await ScopedFactories(_db).OrderBy(f => f.Code).Select(f => new { id = f.Id, code = f.Code, name = f.Name }).ToListAsync());

    /// <summary>Saves the split dialog for one or more orders. Every order is checked first; if any fails nothing is saved.</summary>
    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> SplitSave(string mode, string payload, string? returnUrl)
    {
        List<SplitOrder> input;
        try { input = System.Text.Json.JsonSerializer.Deserialize<List<SplitOrder>>(payload ?? "[]", new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
        catch (System.Text.Json.JsonException) { input = new(); }
        if (input.Count == 0) { this.Fail("Nothing to save."); return Back(returnUrl); }
        var ids = input.Select(i => i.OrderId).ToList();
        var orders = await ScopedOrders(_db).Include(x => x.PoLines).Include(x => x.Products).Include(x => x.Splits).Where(x => ids.Contains(x.Id)).ToListAsync();
        var errors = new List<string>();
        foreach (var i in input)
        {
            var o = orders.FirstOrDefault(x => x.Id == i.OrderId);
            if (o is null) { errors.Add("Order not found."); continue; }
            var pairs = i.Splits.Where(s => s.FactoryId != Guid.Empty && s.Value > 0).Select(s => (s.FactoryId, s.Value)).ToList();
            if (pairs.Count == 0) { errors.Add($"{o.OrderKey}: add at least one factory"); continue; }
            var err = await ApplySplitAsync(o, pairs, byQty: mode == "qty");
            if (err != null) errors.Add($"{o.OrderKey}: {err}");
        }
        if (errors.Count > 0) { this.Fail("Nothing was saved. " + string.Join(" | ", errors.Take(4)) + (errors.Count > 4 ? " …" : "")); return Back(returnUrl); }
        await _db.SaveChangesAsync();
        this.Success(input.Count > 1 ? $"{input.Count} orders split" : "Allocation saved");
        return Back(returnUrl);
    }

    /// <summary>Removes an order's factory allocation (and its OPLs). Refused once anything is planned.</summary>
    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> RemoveAllocation(Guid id)
    {
        var o = await ScopedOrders(_db).Include(x => x.PoLines).Include(x => x.Products).Include(x => x.Splits).FirstOrDefaultAsync(x => x.Id == id); if (o is null) return NotFound();
        var err = await ApplySplitAsync(o, new(), byQty: false);
        if (err != null) this.Fail(err); else { await _db.SaveChangesAsync(); this.Success("Allocation removed"); }
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Bulk allocate, single factory: each ticked order goes 100% to the chosen factory, replacing its allocation.</summary>
    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> BulkAllocate(Guid[] orderIds, Guid factoryId, string? returnUrl)
    {
        if (orderIds.Length == 0 || factoryId == Guid.Empty) { this.Fail("Tick orders and choose a factory."); return Back(returnUrl); }
        var orders = await ScopedOrders(_db).Include(x => x.PoLines).Include(x => x.Products).Include(x => x.Splits).Where(x => orderIds.Contains(x.Id)).ToListAsync();
        var errors = new List<string>();
        foreach (var o in orders)
        {
            var err = await ApplySplitAsync(o, new() { (factoryId, 100m) }, byQty: false);
            if (err != null) errors.Add($"{o.OrderKey}: {err}");
        }
        if (errors.Count > 0) { this.Fail("Nothing was saved. " + string.Join(" | ", errors.Take(4))); return Back(returnUrl); }
        await _db.SaveChangesAsync();
        this.Success($"{orders.Count} orders allocated");
        return Back(returnUrl);
    }

    /// <summary>
    /// OR-R1: a split is given in percent (must total 100%) or in pieces (must total the order quantity). Each split becomes
    /// OPLs that carry its share of the shippable quantity. An empty list removes the allocation. Refused when any OPL is planned.
    /// All checks run before anything changes.
    /// </summary>
    private async Task<string?> ApplySplitAsync(OrderHeader o, List<(Guid factory, decimal value)> pairs, bool byQty)
    {
        if (pairs.GroupBy(p => p.factory).Any(g => g.Count() > 1)) return "A factory appears twice.";
        var orderQty = o.PoLines.Sum(p => p.OrderQty);
        var shipTotal = o.PoLines.Sum(p => p.ShippableQty);
        if (pairs.Count > 0)
        {
            if (o.PoLines.Count == 0 || o.Products.Count == 0 || orderQty <= 0) return "The order needs PO lines and a product type first.";
            if (byQty)
            {
                if (pairs.Any(p => p.value != Math.Floor(p.value))) return "Quantities must be whole pieces.";
                var q = (int)pairs.Sum(p => p.value);
                if (q != orderQty) return $"Split quantities must total {orderQty:N0} (now {q:N0})";
            }
            else if (Math.Abs(pairs.Sum(p => p.value) - 100m) > 0.01m) return $"Splits must total 100% (now {pairs.Sum(p => p.value):0.##}%)";   // TC-042
            var allowed = await ScopedFactories(_db).Select(f => f.Id).ToListAsync();
            if (pairs.Any(p => !allowed.Contains(p.factory))) return "You cannot allocate to a factory outside your scope.";
        }
        if (await _db.Strips.AnyAsync(s => s.Opl!.OrderId == o.Id)) return "This order has planned strips; unload them before changing the allocation.";

        // order quantity per factory: by quantity as entered; by percent rounded, the last factory takes the remainder
        var shares = new List<(Guid factory, decimal pct, int qty)>();
        var left = orderQty;
        for (var i = 0; i < pairs.Count; i++)
        {
            var (f, v) = pairs[i];
            var q = byQty ? (int)v : i == pairs.Count - 1 ? left : (int)Math.Round(orderQty * v / 100m, MidpointRounding.AwayFromZero);
            left -= q;
            shares.Add((f, byQty ? Math.Round(q * 100m / orderQty, 2) : v, q));
        }

        var before = o.Splits.Select(s => new { s.FactoryId, s.SplitPct, s.Qty }).ToList();
        _db.Opls.RemoveRange(await _db.Opls.Where(p => p.OrderId == o.Id).ToListAsync()); _db.OrderSplits.RemoveRange(o.Splits);
        var delivery = o.PoLines.Count == 0 ? Clock.Today : o.PoLines.Min(p => p.DeliveryDate);
        int shipped = 0, n = 0;
        foreach (var (factory, pct, qty) in shares.Where(s => s.qty > 0))
        {
            n++;
            var last = n == shares.Count(s => s.qty > 0);
            var ship = last ? shipTotal - shipped : (int)Math.Round(shipTotal * (decimal)qty / orderQty, MidpointRounding.AwayFromZero);   // OPLs plan the shippable share
            shipped += ship;
            var split = new OrderSplit { OrderId = o.Id, FactoryId = factory, SplitPct = pct, Qty = qty };
            _db.OrderSplits.Add(split);
            foreach (var p in o.Products)
                _db.Opls.Add(new Opl { OrderId = o.Id, OrderSplitId = split.Id, ProductTypeId = p.ProductTypeId, UserOplId = $"{o.OrderKey}#{n}", DeliveryDate = delivery, Qty = ship, ShippableQty = ship });
        }
        var codes = await _db.Factories.Where(f => shares.Select(s => s.factory).Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.Code);
        _audit.Record("OrderSplit", o.Id.ToString(), shares.Count > 0 ? "Factory allocation saved" : "Factory allocation removed", "ALLOCATE",
            shares.Count > 0 ? string.Join(", ", shares.Select(s => $"{codes.GetValueOrDefault(s.factory)} {s.pct:0.##}% ({s.qty:N0})")) : "-", o, before, shares.Select(s => new { s.factory, s.pct, s.qty }));
        return null;
    }

    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> BulkShip(Guid[] orderIds, string? returnUrl)
    {
        var orders = await ScopedOrders(_db).Where(o => orderIds.Contains(o.Id) && o.Status == OrderStatus.Active).ToListAsync();
        foreach (var o in orders) { o.Status = OrderStatus.Shipped; _audit.Record("Order", o.Id.ToString(), "Marked shipped", "UPDATE", o.OrderKey, o); }
        await _db.SaveChangesAsync(); this.Success($"{orders.Count} order(s) marked as shipped.");
        return Back(returnUrl);
    }

    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> BulkDelete(Guid[] orderIds, string? returnUrl)
    {
        var today = Today;
        var orders = await ScopedOrders(_db).Where(o => orderIds.Contains(o.Id)).ToListAsync();
        var blocked = new List<string>();
        foreach (var o in orders.ToList())
        {
            // TC-043: refused when any strip is in production (started on or before today)
            if (await _db.Strips.AnyAsync(s => s.Opl!.OrderId == o.Id && s.StartDate <= today)) { blocked.Add(o.OrderKey); orders.Remove(o); }
        }
        if (blocked.Count > 0) { this.Fail($"Not deleted — strips already in production: {string.Join(", ", blocked.Take(5))}."); return Back(returnUrl); }
        foreach (var o in orders)
        {
            _db.Opls.RemoveRange(await _db.Opls.Where(p => p.OrderId == o.Id).ToListAsync());
            _db.Strips.RemoveRange(await _db.Strips.Where(s => s.Opl!.OrderId == o.Id).ToListAsync());
            _audit.Record("Order", o.Id.ToString(), "Deleted order", "DELETE", o.OrderKey, o);
            _db.Orders.Remove(o);
        }
        await _db.SaveChangesAsync(); this.Success($"{orders.Count} order(s) deleted.");
        return Back(returnUrl);
    }

    // ---------- OR-05 process map ----------
    public static readonly string[] Processes = { "Cutting", "Embroidery", "Printing", "Sewing", "Washing", "Finishing", "Packing" };

    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> SaveProcessMap(Guid id, string[] name, decimal[] workContent)
    {
        var o = await ScopedOrders(_db).FirstOrDefaultAsync(x => x.Id == id); if (o is null) return NotFound();
        var steps = name.Zip(workContent, (n, w) => (n, w)).Where(x => x.n != "").ToList();
        if (steps.Any(x => !Processes.Contains(x.n))) { this.Fail("Choose a process from the list."); return RedirectToAction(nameof(Details), new { id }); }
        if (steps.GroupBy(x => x.n).Any(g => g.Count() > 1)) { this.Fail("A process can appear only once."); return RedirectToAction(nameof(Details), new { id }); }
        if (steps.Any(x => x.w < 0)) { this.Fail("Work content cannot be negative."); return RedirectToAction(nameof(Details), new { id }); }
        var map = await _db.ProcessMaps.Include(m => m.Steps).FirstOrDefaultAsync(m => m.OrderId == id);
        if (map is null) { map = new ProcessMap { OrderId = id }; _db.ProcessMaps.Add(map); }
        else _db.ProcessMapSteps.RemoveRange(map.Steps);
        var splitFactories = await _db.OrderSplits.Where(sp => sp.OrderId == id).Select(sp => sp.FactoryId).ToListAsync();
        var uoms = await _db.UomMappings.Where(u => splitFactories.Contains(u.FactoryId)).ToListAsync();
        var seq = 0;
        foreach (var (n, w) in steps)
            _db.ProcessMapSteps.Add(new ProcessMapStep { ProcessMapId = map.Id, ProcessName = n, WorkContent = w, Seq = ++seq, Uom = uoms.FirstOrDefault(u => u.Department == n)?.Uom ?? "Pieces" });
        _audit.Record("ProcessMap", id.ToString(), "Process map saved", "UPDATE", string.Join(" → ", steps.Select(x => $"{x.n} ({x.w:0.##})")), o);
        await _db.SaveChangesAsync(); this.Success("Process map saved.");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---------- OR-07 learning curve per OPL ----------
    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> OplLearningCurve(Guid id, Guid oplId, Guid? learningCurveId)
    {
        if (!await ScopedOrders(_db).AnyAsync(o => o.Id == id)) return NotFound();
        if (learningCurveId != null && !await _db.LearningCurves.AnyAsync(c => c.Id == learningCurveId)) return NotFound();
        try { await _plan.UpdateOplAsync(oplId, o => o.LearningCurveId = learningCurveId, "Learning curve applied", learningCurveId == null ? "removed" : "applied to the order"); this.Success("Learning curve saved; the plan re-flows from tomorrow."); }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---------- OR-07 close OPL / order efficiency (PB-11) ----------
    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> CloseOpl(Guid id, Guid oplId)
    {
        if (!await ScopedOrders(_db).AnyAsync(o => o.Id == id)) return NotFound();
        try { var shortQty = await _plan.CloseOplAsync(oplId); this.Success($"OPL closed{(shortQty > 0 ? $" - {shortQty:N0} pcs reported short" : "")}."); }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> OplEfficiency(Guid id, Guid oplId, decimal? value, bool reset)
    {
        if (!await ScopedOrders(_db).AnyAsync(o => o.Id == id)) return NotFound();
        if (!reset && (value is null || value < 1 || value > 150)) { this.Fail("Enter an efficiency between 1 and 150%."); return RedirectToAction(nameof(Details), new { id }); }
        var v = reset ? (decimal?)null : value;
        try { await _plan.UpdateOplAsync(oplId, o => o.EfficiencyOverride = v, "Order efficiency edited", v is null ? "reset" : $"{v}% from tomorrow"); this.Success(v is null ? "Order efficiency reset." : "Order efficiency saved; the plan re-flows from tomorrow."); }
        catch (PlanException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Details), new { id });
    }

    // ---------- OR-04 produced quantity upload (feeds Recalibrate) ----------
    [HttpPost, RequirePermission(Permissions.OrdersEdit)]
    public async Task<IActionResult> UploadProduced(Guid id, IFormFile? file)
    {
        var o = await ScopedOrders(_db).FirstOrDefaultAsync(x => x.Id == id); if (o is null) return NotFound();
        if (file is null || file.Length == 0 || file.Length > 10_000_000 || Path.GetExtension(file.FileName).ToLowerInvariant() is not (".xlsx" or ".csv"))
        { this.Fail("Choose an .xlsx or .csv file (max 10 MB) with columns: Opl, Line, Date, Qty."); return RedirectToAction(nameof(Details), new { id }); }
        List<(int Row, Dictionary<string, string> Values)> rows;
        try { await using var s = file.OpenReadStream(); rows = OrderImportService.ReadRows(s, file.FileName); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException) { this.Fail("The file could not be read."); return RedirectToAction(nameof(Details), new { id }); }
        var opls = await _db.Opls.Include(p => p.OrderSplit).Where(p => p.OrderId == id).ToListAsync();
        var lines = await _db.Lines.ToListAsync();
        var errors = new List<string>(); var parsed = new List<(Opl opl, Line line, DateOnly date, int qty)>();
        foreach (var (n, v) in rows)
        {
            string G(string k) => v.TryGetValue(k, out var x) ? x.Trim() : "";
            var opl = opls.FirstOrDefault(p => p.UserOplId.Equals(G("Opl"), StringComparison.OrdinalIgnoreCase)) ?? (opls.Count == 1 && G("Opl") == "" ? opls[0] : null);
            if (opl is null) { errors.Add($"Row {n}: unknown OPL '{G("Opl")}'."); continue; }
            var line = lines.FirstOrDefault(l => l.FactoryId == opl.OrderSplit!.FactoryId && l.Code.Equals(G("Line"), StringComparison.OrdinalIgnoreCase));
            if (line is null) { errors.Add($"Row {n}: line '{G("Line")}' is not a line of that OPL's factory."); continue; }
            if (!OrderImportService.ParseDate(G("Date"), out var date)) { errors.Add($"Row {n}: '{G("Date")}' is not a valid date."); continue; }
            if (date > Today) { errors.Add($"Row {n}: {date:dd-MM-yyyy} is in the future."); continue; }
            if (!int.TryParse(G("Qty"), out var qty) || qty < 0) { errors.Add($"Row {n}: Qty must be a whole number, 0 or more."); continue; }
            parsed.Add((opl, line, date, qty));
        }
        if (errors.Count > 0 || parsed.Count == 0) { this.Fail(errors.Count > 0 ? $"Nothing saved - {errors.Count} error(s): {string.Join(" ", errors.Take(3))}" : "The file has no rows."); return RedirectToAction(nameof(Details), new { id }); }
        var existing = await _db.ProducedQtys.Where(p => p.Opl!.OrderId == id).ToListAsync();
        foreach (var (opl, line, date, qty) in parsed)
        {
            var row = existing.FirstOrDefault(p => p.OplId == opl.Id && p.LineId == line.Id && p.Date == date);
            if (row is null) _db.ProducedQtys.Add(new ProducedQty { OplId = opl.Id, LineId = line.Id, Date = date, Department = "Sewing", Qty = qty }); else row.Qty = qty;
        }
        _audit.Record("ProducedQty", id.ToString(), "Uploaded produced quantities", "UPDATE", $"{parsed.Count} row(s), {parsed.Sum(p => p.qty):N0} pcs", o);
        await _db.SaveChangesAsync(); this.Success($"{parsed.Count} produced-quantity row(s) saved. Run Recalibrate on the board to apply them.");
        return RedirectToAction(nameof(Details), new { id });
    }

    private IActionResult Back(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index));
}
