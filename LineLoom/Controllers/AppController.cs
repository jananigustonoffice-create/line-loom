using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;

namespace LineLoom.Controllers;

/// <summary>Shared server-side scoping (G-08): admins see everything; other roles see only the factories and
/// buyers assigned on their employee record. Enforced in queries, not just hidden in menus.</summary>
public abstract class AppController : Controller
{
    protected ICurrentUser Me => HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
    protected bool IsAdmin => Me.Has("*");

    protected Guid[] FactoryIds => User.FindAll("factory").Select(c => Guid.Parse(c.Value)).ToArray();
    protected Guid[] BuyerIds => User.FindAll("buyer").Select(c => Guid.Parse(c.Value)).ToArray();

    protected IQueryable<Factory> ScopedFactories(LineLoomDbContext db)
        => IsAdmin ? db.Factories : db.Factories.Where(f => FactoryIds.Contains(f.Id));

    protected IQueryable<OrderHeader> ScopedOrders(LineLoomDbContext db)
    {
        var q = db.Orders.AsQueryable();
        if (IsAdmin) return q;
        var buyers = BuyerIds; var factories = FactoryIds;
        if (buyers.Length == 0 && factories.Length == 0) return q.Where(o => false);   // nothing assigned on the employee record = nothing visible (G-08)
        // buyer scope applies when buyers are assigned; factory scope applies to orders that are already allocated
        if (buyers.Length > 0) q = q.Where(o => buyers.Contains(o.BuyerId));
        if (factories.Length > 0) q = q.Where(o => !o.Splits.Any() || o.Splits.Any(s => factories.Contains(s.FactoryId)));
        return q;
    }

    protected static DateOnly Today => LineLoom.Services.Clock.Today;
}
