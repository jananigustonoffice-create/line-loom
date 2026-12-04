using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

/// <summary>Quick search (Ctrl+K): orders, TnA templates and factories the signed-in user can see.</summary>
public class SearchController : AppController
{
    private readonly LineLoomDbContext _db;
    public SearchController(LineLoomDbContext db) => _db = db;

    [HttpGet("/api/v1/search")]
    public async Task<IActionResult> Find(string? q)
    {
        q = (q ?? "").Trim();
        if (q.Length < 2) return Json(Array.Empty<object>());
        var orders = await ScopedOrders(_db).Where(o => o.OrderKey.Contains(q) || o.Style.Contains(q) || o.BuyerPo.Contains(q) || o.Buyer!.Name.Contains(q))
            .OrderBy(o => o.Status).ThenBy(o => o.OrderKey).Take(8)
            .Select(o => new { kind = "Order", title = o.OrderKey, sub = o.Buyer!.Name + " · " + o.Style + " · PO " + o.BuyerPo + (o.Status == OrderStatus.Shipped ? " · shipped" : ""), url = "/Orders/Details/" + o.Id })
            .ToListAsync();
        var templates = await _db.TnaTemplates.Where(t => t.Name.Contains(q)).OrderBy(t => t.Name).Take(5)
            .Select(t => new { kind = "TnA template", title = t.Name, sub = (t.Status == TemplateStatus.Complete ? "Complete" : "Incomplete") + " · " + t.TotalDurationDays + " days", url = "/Tna/TemplateView/" + t.Id })
            .ToListAsync();
        var factories = await ScopedFactories(_db).Where(f => f.Name.Contains(q) || f.Code.Contains(q)).OrderBy(f => f.Name).Take(5)
            .Select(f => new { kind = "Factory", title = f.Name, sub = "Lines, shifts and calendar", url = "/Factories/Shift/" + f.Id })
            .ToListAsync();
        return Json(orders.Concat(templates).Concat(factories));
    }
}
