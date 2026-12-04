using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

// Read side of the planning boards: nothing here changes data.
public partial class PlanningService
{
    /// <summary>PB-04: OPLs that still have quantity to plan. Tabs: TnA completed / TnA pending / all OPLs.</summary>
    public async Task<object> GetOrderListAsync(string tab, IReadOnlyCollection<Guid> factoryIds)
    {
        var allowed = await AllowedFactoryIdsAsync();
        var fIds = factoryIds.Count == 0 ? allowed : factoryIds.Where(allowed.Contains).ToList();
        var opls = await _db.Opls.Where(o => o.Status == OplStatus.Open && fIds.Contains(o.OrderSplit!.FactoryId))
            .Select(o => new
            {
                o.Id, o.OrderId, o.UserOplId, o.Qty, o.DeliveryDate, o.ProductTypeId, FactoryId = o.OrderSplit!.FactoryId, FactoryName = o.OrderSplit.Factory!.Name,
                o.Order!.OrderKey, o.Order.Style, Po = o.Order.BuyerPo, Buyer = o.Order.Buyer!.Name, HasTna = o.Order.TnaSteps.Any(),
                Planned = _db.Strips.Where(s => s.OplId == o.Id).Sum(s => (int?)s.Qty) ?? 0,
            }).ToListAsync();
        var orderIds = opls.Select(o => o.OrderId).Distinct().ToList();
        var smv = await _db.OrderProducts.Where(p => orderIds.Contains(p.OrderId)).ToListAsync();
        return opls.Where(o => o.Qty - o.Planned > 0 && (tab == "OPL" || (tab == "TNA_COMPLETED" ? o.HasTna : !o.HasTna)))
            .OrderBy(o => o.DeliveryDate).ThenBy(o => o.OrderKey)
            .Select(o => new
            {
                o.Id, o.OrderId, o.OrderKey, o.UserOplId, o.Style, o.Po, o.Buyer, o.FactoryId, o.FactoryName, o.DeliveryDate, o.Qty,
                remaining = o.Qty - o.Planned, smv = smv.FirstOrDefault(p => p.OrderId == o.OrderId && p.ProductTypeId == o.ProductTypeId)?.Smv ?? 0,
            }).ToList();
    }

    public async Task<object> GetPlannedNumbersAsync(Guid stripId)
    {
        var s = await _db.Strips.Include(x => x.Days).Include(x => x.Line).FirstOrDefaultAsync(x => x.Id == stripId) ?? throw PlanException.NotFound("Strip");
        if (!(await AllowedFactoryIdsAsync()).Contains(s.Line!.FactoryId)) throw PlanException.NotFound("Strip");
        return new { s.Id, s.Qty, line = s.Line.Code, start = s.StartDate, end = s.EndDate,
            days = s.Days.OrderBy(d => d.Date).Select(d => new { d.Date, qty = d.PlannedQty, eff = d.PlannedEffPct, actual = d.ActualQty }).ToList() };
    }
    


    public async Task<object> GetOplDetailsAsync(Guid oplId)
    {
        var o = await _db.Opls.Include(x => x.Order).ThenInclude(x => x!.Buyer).Include(x => x.ProductType).Include(x => x.OrderSplit).ThenInclude(x => x!.Factory)
            .FirstOrDefaultAsync(x => x.Id == oplId) ?? throw PlanException.NotFound("OPL");
        if (!(await AllowedFactoryIdsAsync()).Contains(o.OrderSplit!.FactoryId)) throw PlanException.NotFound("OPL");
        var smv = await _db.OrderProducts.Where(p => p.OrderId == o.OrderId && p.ProductTypeId == o.ProductTypeId).Select(p => p.Smv).FirstOrDefaultAsync();
        var po = await _db.OrderPoLines.Where(p => p.OrderId == o.OrderId).OrderBy(p => p.DeliveryDate).FirstOrDefaultAsync();
        var planned = await _db.Strips.Where(s => s.OplId == oplId).SumAsync(s => (int?)s.Qty) ?? 0;
        return new
        {
            o.Id, o.UserOplId, typeOfOrder = o.Order!.TypeOfOrder.ToString(), buyer = o.Order.Buyer?.Name, po = o.Order.BuyerPo, style = o.Order.Style, season = o.Order.Season,
            color = o.Order.Color, orderKey = o.Order.OrderKey, productType = o.ProductType?.Name, smv, qty = o.Qty, planned, delivery = o.DeliveryDate,
            destination = po?.Destination, factory = o.OrderSplit.Factory?.Name, status = o.Status.ToString(), o.EfficiencyOverride, o.OverridingFactor, o.LearningCurveId,
        };
    }

    /// <summary>PB-10: plan vs actual by department for the OPL (sewing).</summary>
    public async Task<object> GetOplProgressAsync(Guid oplId)
    {
        var details = await GetOplDetailsAsync(oplId);
        var today = Clock.Today;
        var plannedToDate = await _db.StripDays.Where(d => d.Strip!.OplId == oplId && d.Date < today).SumAsync(d => (int?)d.PlannedQty) ?? 0;
        var produced = await _db.ProducedQtys.Where(p => p.OplId == oplId).SumAsync(p => (int?)p.Qty) ?? 0;
        var byDay = await _db.ProducedQtys.Where(p => p.OplId == oplId).GroupBy(p => p.Date).Select(g => new { date = g.Key, qty = g.Sum(x => x.Qty) }).OrderBy(x => x.date).ToListAsync();
        return new { opl = details, department = "Sewing", plannedToDate, produced, byDay };
    }


    public async Task<object> GetMaterialsAsync(Guid orderId)
    {
        var allowed = await AllowedFactoryIdsAsync();
        var ok = await _db.Opls.AnyAsync(o => o.OrderId == orderId && allowed.Contains(o.OrderSplit!.FactoryId));
        if (!ok) throw PlanException.NotFound("Order");
        return (await _db.MaterialLines.Where(m => m.OrderId == orderId).OrderBy(m => m.ArticleCode).ToListAsync())
            .Select(m => new { m.ArticleCode, m.ArticleName, m.RequiredQty, m.BomUom, m.InhouseQty, pct = m.RequiredQty <= 0 ? 0 : Math.Round(m.InhouseQty / m.RequiredQty * 100, 1), m.Supplier }).ToList();
    }

    public async Task<List<object>> GetTasksAsync()
        => (await _db.BackgroundTasks.OrderByDescending(t => t.StartedAt).ThenByDescending(t => t.CreatedAt).Take(50).ToListAsync())
            .Select(t => (object)new { t.Id, t.Name, t.Action, started = t.StartedAt, completed = t.CompletedAt, status = t.Status.ToString(), t.ResultJson }).ToList();
}
