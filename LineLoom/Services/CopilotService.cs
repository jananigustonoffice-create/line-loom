using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Services;

public record CopilotAnswer(string Text, CopilotTable? Table = null);
public record CopilotTable(string[] Columns, List<string[]> Rows);

/// <summary>
/// G-10 planning copilot. Read-only and rule-based: it recognises common planning questions and answers them from live data,
/// always inside the signed-in user's factory / buyer scope. It never writes data and sends nothing outside this system.
/// (The spec's LLM text-to-SQL variant can replace <see cref="AskAsync"/> later without changing the screens.)
/// </summary>
public class CopilotService
{
    public static readonly string[] Suggested =
    {
        "How many open orders do we have?", "Top 5 buyers by order quantity", "Show open orders by factory",
        "Which orders are at risk of missing their delivery date?", "How many TnA steps are overdue?",
    };

    private readonly LineLoomDbContext _db;
    private readonly InsightsService _insights;
    public CopilotService(LineLoomDbContext db, InsightsService insights) { _db = db; _insights = insights; }

    public async Task<CopilotAnswer> AskAsync(string question)
    {
        var t = (question ?? "").ToLowerInvariant();
        var facts = await _insights.OrderFactsAsync();
        if (t.Contains("open orders") && t.Contains("factory"))
        {
            var ids = facts.Select(f => f.Id).ToList();
            var by = await _db.OrderSplits.Where(s => ids.Contains(s.OrderId)).GroupBy(s => s.Factory!.Name).Select(g => new { Name = g.Key, N = g.Select(x => x.OrderId).Distinct().Count() }).OrderBy(x => x.Name).ToListAsync();
            var rows = by.Select(x => new[] { x.Name, x.N.ToString() }).ToList(); rows.Add(new[] { "Not allocated", facts.Count(f => !f.Allocated).ToString() });
            return new CopilotAnswer("Open orders by factory:", new CopilotTable(new[] { "Factory", "Orders" }, rows));
        }
        if (t.Contains("open orders")) return new CopilotAnswer($"{facts.Count} open orders, {facts.Sum(f => f.Qty):N0} pieces in total.");
        if (t.Contains("buyer"))
        {
            var top = facts.GroupBy(f => f.Buyer).Select(g => new { Buyer = g.Key, Qty = g.Sum(x => x.Qty) }).OrderByDescending(x => x.Qty).Take(5).ToList();
            return top.Count == 0 ? new CopilotAnswer("There are no open orders yet.")
                : new CopilotAnswer("Top buyers by open order quantity:", new CopilotTable(new[] { "#", "Buyer", "Pieces" }, top.Select((x, i) => new[] { (i + 1).ToString(), x.Buyer, x.Qty.ToString("N0") }).ToList()));
        }
        if (t.Contains("risk") || t.Contains("miss") || t.Contains("late") || t.Contains("delay") && t.Contains("order"))
        {
            var late = facts.Where(f => f.Planned > 0 && f.LateDays > 0).OrderByDescending(f => f.LateDays).ToList();
            if (late.Count == 0) return new CopilotAnswer("No planned order misses its delivery date.");
            return new CopilotAnswer($"{late.Count} planned order(s) miss delivery:", new CopilotTable(new[] { "Order", "Days late", "Sewing end", "Delivery" },
                late.Select(f => new[] { f.Key, f.LateDays.ToString(), f.Ped?.ToString("dd-MM-yyyy") ?? "", f.Delivery?.ToString("dd-MM-yyyy") ?? "" }).ToList()));
        }
        if (t.Contains("overdue") || t.Contains("tna"))
        {
            var today = Clock.Today; var ids = facts.Select(f => f.Id).ToList();
            var n = await _db.TnaSteps.Where(s => ids.Contains(s.OrderId) && s.Status != StepStatus.Done && s.TargetDate < today).Select(s => s.TemplateStep!.Critical).ToListAsync();
            if (t.Contains("without") || t.Contains("no tna")) return new CopilotAnswer($"{facts.Count(f => !f.HasTna)} open orders have no TnA assigned.");
            return new CopilotAnswer($"{n.Count} TnA steps are overdue ({n.Count(c => c)} critical).");
        }
        if (t.Contains("unplanned") || t.Contains("not planned") || t.Contains("not fully planned"))
        {
            var un = facts.Where(f => f.Allocated && f.Planned < f.Qty).ToList();
            return new CopilotAnswer($"{un.Count} allocated orders are not completely planned ({un.Sum(f => f.Qty - f.Planned):N0} pieces still to plan).");
        }
        if (t.Contains("not allocated") || t.Contains("no factory") || t.Contains("unallocated")) return new CopilotAnswer($"{facts.Count(f => !f.Allocated)} open orders have no factory allocation.");
        return new CopilotAnswer("I can answer questions about open orders, buyers, factories, orders at risk, overdue TnA steps, unplanned quantity and unallocated orders. Try one of the suggestions.");
    }
}
