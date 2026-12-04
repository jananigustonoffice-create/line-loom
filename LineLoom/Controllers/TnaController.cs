using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class TemplatesVm
{
    public PagedResult<TnaTemplate> Page { get; set; } = new();
    public string? Q { get; set; }
    public string? Status { get; set; }
    public Dictionary<Guid, int> AssignedCounts { get; set; } = new();
}

public class TemplateEditVm
{
    public TnaTemplate Template { get; set; } = new();
    public List<TnaStepLibrary> Library { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    public List<MasterAttribute> Buyers { get; set; } = new();
    public List<Team> Teams { get; set; } = new();
    public List<AppUser> Users { get; set; } = new();
    public bool InUse { get; set; }
}

public class TemplateViewVm
{
    public TnaTemplate Template { get; set; } = new();
    public List<TnaTemplateStep> Steps { get; set; } = new();
    public List<Guid> CriticalPath { get; set; } = new();
    public int? Duration { get; set; }
    public int AssignedOrders { get; set; }
    public string Name(Guid stepId) => Steps.FirstOrDefault(s => s.Id == stepId)?.LibraryStep?.Name ?? "";
    public List<string> PrereqNames(TnaTemplateStep s)
        => s.Prereqs.Select(p => Steps.FirstOrDefault(x => x.Id == p.PrerequisiteStepId)).Where(x => x != null).OrderBy(x => x!.Seq).Select(x => x!.LibraryStep?.Name ?? "").ToList();
    public static string PersonLabel(AppUser? u) => u is null ? "" : string.IsNullOrWhiteSpace(u.EmpId) ? u.Name : $"{u.Name} ({u.EmpId})";
}

public class UpdatesFilter
{
    public string Bucket { get; set; } = "Overdue";
    public Guid? Buyer { get; set; }
    public string? Style { get; set; }
    public string? Season { get; set; }
    public string? Po { get; set; }
    public string? Color { get; set; }
    public string? OrderId { get; set; }
    public string? Critical { get; set; }   // true | false
    public string? InProg { get; set; }     // yes = only in progress | no = not started
    public Guid? Step { get; set; }
    public Guid? Team { get; set; }
    public Guid? Person { get; set; }
    public string? Prereq { get; set; }   // complete | pending
    public DateOnly? TargetFrom { get; set; }
    public DateOnly? TargetTo { get; set; }
    /// <summary>Number of filters in use (the "Clear filters (n)" button).</summary>
    public int Count => new object?[] { Buyer, Style, Season, Po, Color, OrderId, Critical, InProg, Step, Team, Person, Prereq, TargetFrom, TargetTo }
        .Count(v => v is string s ? !string.IsNullOrWhiteSpace(s) : v != null);
}

/// <summary>The expandable step panel (TnA Updates row, or ✎ in the order's TnA modal).</summary>
public class StepPanelVm
{
    public TnaStep Step { get; set; } = new();
    public OrderHeader Order { get; set; } = new();
    /// <summary>The order's steps that this step waits for (none = starts at the anchor).</summary>
    public List<TnaStep> Prereqs { get; set; } = new();
    public bool CanAct { get; set; }
    public bool ApprovalsEnabled { get; set; }
    public string ReturnUrl { get; set; } = "/Tna/Updates";
    public DateOnly Today { get; set; }
    public bool PrereqsDone => Prereqs.All(p => p.Status == StepStatus.Done);
    public static readonly string[] DelayReasons = { "RM quality problem", "Supplier delay", "Buyer comments pending", "Capacity issue", "Sample rejected", "Other" };
}

public class UpdatesVm
{
    public UpdatesFilter F { get; set; } = new();
    public PagedResult<StepPanelVm> Page { get; set; } = new();
    public Dictionary<string, int> Counts { get; set; } = new();
    public List<MasterAttribute> Buyers { get; set; } = new();
    public List<TnaStepLibrary> Library { get; set; } = new();
    public List<Team> Teams { get; set; } = new();
    public List<AppUser> People { get; set; } = new();
    public List<string> Styles { get; set; } = new();
    public List<string> Seasons { get; set; } = new();
    public List<string> Pos { get; set; } = new();
    public List<string> Colors { get; set; } = new();
    public AccountConfig Config { get; set; } = new();
}

public record AssignRow(Guid Id, string Key, string Buyer, string Style, string? Season, string Po, string Color, string ProductType, decimal? Smv, int Qty,
    DateOnly? Delivery, string Factories, DateOnly FirstTarget, bool Tight, string? CurrentTna);
public class AssignVm
{
    public TnaTemplate Template { get; set; } = new();
    public int Duration { get; set; }
    public string Scope { get; set; } = "match";   // match | all
    public string Mode { get; set; } = "TODAY";    // TODAY | DELIVERY
    public string? Q { get; set; }
    public Guid? Buyer { get; set; }
    public string? Season { get; set; }
    public Guid? Pt { get; set; }
    public string? Fac { get; set; }   // factory id | none
    public string? Tna { get; set; }   // yes | no
    public List<AssignRow> Rows { get; set; } = new();
    public int Total { get; set; }
    public List<MasterAttribute> Buyers { get; set; } = new();
    public List<MasterAttribute> ProductTypes { get; set; } = new();
    public List<Factory> Factories { get; set; } = new();
    public List<string> Seasons { get; set; } = new();
}

public class BoardFilter
{
    public string? Order { get; set; }
    public DateOnly? DelFrom { get; set; }
    public DateOnly? DelTo { get; set; }
    public List<Guid> Buyer { get; set; } = new();
    public List<string> Style { get; set; } = new();
    public List<string> Status { get; set; } = new();
    public List<Guid> Team { get; set; } = new();
    public List<Guid> Person { get; set; } = new();
    public List<string> Season { get; set; } = new();
    public List<string> Po { get; set; } = new();
    public List<string> Color { get; set; } = new();
    public bool StepFilter => Status.Count > 0 || Team.Count > 0 || Person.Count > 0;
    public int Count => (string.IsNullOrWhiteSpace(Order) ? 0 : 1) + (DelFrom != null || DelTo != null ? 1 : 0)
        + new System.Collections.ICollection[] { Buyer, Style, Status, Team, Person, Season, Po, Color }.Count(c => c.Count > 0);
}

public record BoardStep(Guid Id, string Name, DateOnly Target, DateOnly? Expected, DateOnly? Completed, StepStatus Status, bool Critical, string? Team, List<string> People, string Cat, bool Dim)
{
    /// <summary>Where the marker sits: completed date, else a later expected date, else the target.</summary>
    public DateOnly Pos => Status == StepStatus.Done && Completed != null ? Completed.Value : Expected is { } e && e > Target ? e : Target;
}
public record BoardOrder(Guid Id, string Key, string Buyer, DateOnly? Delivery, List<BoardStep> Steps);
public class TnaBoardVm
{
    public DateOnly From { get; set; }
    public string View { get; set; } = "Weekly";   // Weekly | Monthly
    public bool Weekly => View == "Weekly";
    public int Days => Weekly ? 56 : 183;
    public int W => Weekly ? 24 : 7;
    public BoardFilter F { get; set; } = new();
    /// <summary>Filter dialog values per category: (value, label).</summary>
    public Dictionary<string, List<(string Value, string Label)>> Options { get; set; } = new();
    public PagedResult<BoardOrder> Page { get; set; } = new();
    public DateOnly Today { get; set; }
}

public class OrderStepsVm
{
    public OrderHeader Order { get; set; } = new();
    public DateOnly? Delivery { get; set; }
    public int Qty { get; set; }
    public List<(TnaStep Step, bool PrereqsDone, bool CanAct)> Rows { get; set; } = new();
    public int Slight { get; set; }
    public DateOnly Today { get; set; }
    public Guid? Highlight { get; set; }
    public string ReturnUrl { get; set; } = "/Tna/Board";
}

public record ApprovalRow(Guid Id, string Step, string OrderKey, string RequestedBy, DateOnly Current, DateOnly Requested, string? Reason, ApprovalStatus Status, string? Comment);
public class ApprovalsVm
{
    public string Tab { get; set; } = "Pending Approval";
    public List<ApprovalRow> Rows { get; set; } = new();
    public bool Enabled { get; set; }
    public bool CanDecide { get; set; }
}

public class TnaController : AppController
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    private readonly TnaService _tna;
    public TnaController(LineLoomDbContext db, AuditService audit, TnaService tna) { _db = db; _audit = audit; _tna = tna; }

    // ======================= TN-01 templates =======================
    [RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> Templates(string? q, string? status, int page = 1, int pageSize = 20)
    {
        var query = _db.TnaTemplates.Include(t => t.Factory).Include(t => t.Buyer).Include(t => t.Steps).AsQueryable();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(t => t.Name.Contains(q));
        if (status == "Complete") query = query.Where(t => t.Status == TemplateStatus.Complete);
        else if (status == "Incomplete") query = query.Where(t => t.Status == TemplateStatus.Draft);
        var paged = await query.OrderBy(t => t.Name).ToPagedAsync(page, pageSize);
        var ids = paged.Items.Select(t => t.Id).ToList();
        var counts = await _db.Orders.Where(o => o.TnaTemplateId != null && ids.Contains(o.TnaTemplateId.Value)).GroupBy(o => o.TnaTemplateId!.Value).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        return View(new TemplatesVm { Page = paged, Q = q, Status = status, AssignedCounts = counts.ToDictionary(c => c.Key, c => c.N) });
    }

    private async Task<TnaTemplate?> LoadTemplateAsync(Guid id)
        => await _db.TnaTemplates.Include(t => t.Factory).Include(t => t.Buyer)
            .Include(t => t.Steps).ThenInclude(s => s.LibraryStep).Include(t => t.Steps).ThenInclude(s => s.Team)
            .Include(t => t.Steps).ThenInclude(s => s.Prereqs).Include(t => t.Steps).ThenInclude(s => s.People).ThenInclude(p => p.User)
            .AsSplitQuery().FirstOrDefaultAsync(t => t.Id == id);

    private static TemplateViewVm ViewModel(TnaTemplate t, int assigned)
    {
        var defs = TnaService.Defs(t.Steps);
        var bad = t.Steps.Count == 0 || TnaRules.FindLoop(defs).Count > 0;
        return new TemplateViewVm
        {
            Template = t, Steps = t.Steps.OrderBy(s => s.Seq).ToList(), AssignedOrders = assigned,
            CriticalPath = bad ? new() : TnaRules.CriticalPath(defs), Duration = bad ? null : TnaRules.TotalDuration(defs),
        };
    }

    /// <summary>Template details: steps, critical path, duration, with Edit / Copy / Download / Assign TnA.</summary>
    [RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> TemplateView(Guid id)
    {
        var t = await LoadTemplateAsync(id);
        if (t is null) { this.Fail("Template not found. It may have been deleted."); return RedirectToAction(nameof(Templates)); }
        return View(ViewModel(t, await _db.Orders.CountAsync(o => o.TnaTemplateId == id)));
    }

    /// <summary>Template details as an Excel sheet (same columns as the prototype's download).</summary>
    [RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> TemplateDownload(Guid id)
    {
        var t = await LoadTemplateAsync(id); if (t is null) return NotFound();
        var vm = ViewModel(t, 0);
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Sheet0");
        ws.Cell(1, 1).Value = "Template Name"; ws.Cell(1, 2).Value = t.Name;
        ws.Cell(2, 1).Value = "Status"; ws.Cell(2, 2).Value = t.Status == TemplateStatus.Complete ? "Complete" : "Incomplete";
        var head = new[] { "Reorder after", "Step", "Stage", "Critical (Y/N)", "Responsible team", "Pre-requisite", "Build Allowance", "People in charge" };
        for (var i = 0; i < head.Length; i++) ws.Cell(4, i + 1).Value = head[i];
        ws.Range(1, 1, 2, 2).Style.Font.Bold = true; ws.Range(4, 1, 4, head.Length).Style.Font.Bold = true;
        var r = 5;
        foreach (var s in vm.Steps)
        {
            ws.Cell(r, 1).Value = s.Seq; ws.Cell(r, 2).Value = s.LibraryStep?.Name; ws.Cell(r, 3).Value = s.LibraryStep is null ? "" : TnaRules.StageLabel(s.LibraryStep.Stage);
            ws.Cell(r, 4).Value = s.Critical ? "true" : "false"; ws.Cell(r, 5).Value = s.Team?.Name ?? "";
            ws.Cell(r, 6).Value = string.Join(",", vm.PrereqNames(s)); if (s.DurationDays > 0) ws.Cell(r, 7).Value = s.DurationDays;
            ws.Cell(r, 8).Value = string.Join(", ", s.People.Select(p => TemplateViewVm.PersonLabel(p.User))); r++;
        }
        ws.Column(1).Width = 16; ws.Column(2).Width = 44; ws.Column(3).Width = 18; ws.Columns(4, 8).Width = 18;
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "tna-template-details.xlsx");
    }

    [RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> TemplateEdit(Guid? id)
    {
        var vm = new TemplateEditVm
        {
            Library = await _db.TnaStepLibrary.OrderBy(l => l.Stage).ThenBy(l => l.Seq).ThenBy(l => l.Name).ToListAsync(),
            Factories = await ScopedFactories(_db).OrderBy(f => f.Name).ToListAsync(),
            Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).ToListAsync(),
            Teams = await _db.Teams.OrderBy(t => t.Name).ToListAsync(),
            Users = await _db.Users.Include(u => u.Team).Where(u => u.Status == UserStatus.Active && u.Name != "").OrderBy(u => u.Name).ToListAsync(),
        };
        if (id != null)
        {
            var t = await LoadTemplateAsync(id.Value);
            if (t is null) { this.Fail("Template not found. It may have been deleted."); return RedirectToAction(nameof(Templates)); }
            vm.Template = t;
            vm.InUse = await _db.TnaSteps.AnyAsync(s => s.TemplateStep!.TemplateId == id);
        }
        return View(vm);
    }

    /// <summary>One step of the template wizard, posted as JSON. Pre-requisites are 1-based positions in the posted list.</summary>
    public record StepJson(Guid Lib, int Dur, Guid? Team, bool Crit, List<int>? Pre, List<Guid>? People, int Allow);

    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> TemplateSave(Guid? id, string name, Guid? factoryId, Guid? buyerId, string stepsJson, bool draft = false)
    {
        name = (name ?? "").Trim();
        List<StepJson> chosen;
        try { chosen = System.Text.Json.JsonSerializer.Deserialize<List<StepJson>>(stepsJson ?? "[]", new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
        catch (System.Text.Json.JsonException) { chosen = new(); }
        var lib = await _db.TnaStepLibrary.ToListAsync();
        var lockStep = LockedStep(lib);
        string? error = null;
        if (name == "") error = "Template name is required.";
        else if (chosen.Count == 0) error = "Select at least one step.";
        else if (chosen.Any(c => lib.All(l => l.Id != c.Lib)) || chosen.GroupBy(c => c.Lib).Any(g => g.Count() > 1)) error = "Each step can be selected once, from the step master list.";
        else if (lockStep != null && chosen.All(c => c.Lib != lockStep.Id)) error = $"{lockStep.Name} is always included.";
        else if (chosen.Any(s => s.Dur < 0 || s.Dur > 3650)) error = "Durations must be between 0 and 3650 days.";
        else if (chosen.Select((c, i) => (c, i)).Any(x => (x.c.Pre ?? new()).Any(p => p < 1 || p > chosen.Count || p == x.i + 1))) error = "A pre-requisite must be another selected step.";
        else if (await _db.TnaTemplates.AnyAsync(t => t.Name == name && t.Id != id)) error = "A template with that name already exists.";
        var tempIds = chosen.Select(_ => Guid.NewGuid()).ToList();
        List<TnaRules.StepDef> Defs() => chosen.Select((c, i) => new TnaRules.StepDef(tempIds[i], c.Dur, (c.Pre ?? new()).Distinct().Select(p => tempIds[p - 1]).ToList(), c.Crit)).ToList();
        if (error is null)
        {
            var loop = TnaRules.FindLoop(Defs());   // TC-050
            if (loop.Count > 0)
                error = $"Loop in pre-requisites: {string.Join(" → ", loop.Select(g => lib.First(l => l.Id == chosen[tempIds.IndexOf(g)].Lib).Name))}. Break the loop and save again.";
        }
        if (error != null) { this.Fail(error); return id is null ? RedirectToAction(nameof(TemplateEdit)) : RedirectToAction(nameof(TemplateEdit), new { id }); }

        var tpl = id is null ? new TnaTemplate() : await _db.TnaTemplates.Include(t => t.Steps).ThenInclude(s => s.Prereqs).Include(t => t.Steps).ThenInclude(s => s.People).AsSplitQuery().FirstOrDefaultAsync(t => t.Id == id);
        if (tpl is null) return NotFound();
        tpl.Name = name; tpl.FactoryId = factoryId; tpl.BuyerId = buyerId; tpl.Status = draft ? TemplateStatus.Draft : TemplateStatus.Complete;
        if (id is null) _db.TnaTemplates.Add(tpl);

        var existing = tpl.Steps.ToDictionary(s => s.LibraryStepId);
        var removed = existing.Values.Where(e => chosen.All(c => c.Lib != e.LibraryStepId)).ToList();
        if (removed.Count > 0 && id != null && await _db.TnaSteps.AnyAsync(s => removed.Select(r => r.Id).Contains(s.TemplateStepId)))
        { this.Fail("This template is assigned to orders; steps already in use cannot be removed. Copy the template instead."); return RedirectToAction(nameof(TemplateEdit), new { id }); }

        // pre-requisite links and people are rebuilt from the posted wizard state
        foreach (var s in tpl.Steps) { _db.TnaTemplateStepPrereqs.RemoveRange(s.Prereqs); _db.TnaTemplateStepPeople.RemoveRange(s.People); }
        var removedIds = removed.Select(r => r.Id).ToList();
        _db.TnaTemplateStepPrereqs.RemoveRange(await _db.TnaTemplateStepPrereqs.Where(p => removedIds.Contains(p.PrerequisiteStepId)).ToListAsync());
        _db.TnaTemplateSteps.RemoveRange(removed);

        var users = await _db.Users.Select(u => u.Id).ToListAsync();
        var saved = new List<TnaTemplateStep>();
        for (var i = 0; i < chosen.Count; i++)
        {
            var c = chosen[i];
            if (!existing.TryGetValue(c.Lib, out var ts)) { ts = new TnaTemplateStep { TemplateId = tpl.Id, LibraryStepId = c.Lib }; _db.TnaTemplateSteps.Add(ts); }
            ts.Seq = i + 1; ts.DurationDays = c.Dur; ts.TeamId = c.Team; ts.Critical = c.Crit; ts.BuildAllowanceDays = Math.Max(0, c.Allow);
            saved.Add(ts);
        }
        for (var i = 0; i < chosen.Count; i++)
        {
            foreach (var p in (chosen[i].Pre ?? new()).Distinct()) _db.TnaTemplateStepPrereqs.Add(new TnaTemplateStepPrereq { TemplateStepId = saved[i].Id, PrerequisiteStepId = saved[p - 1].Id });
            foreach (var u in (chosen[i].People ?? new()).Distinct().Where(users.Contains)) _db.TnaTemplateStepPeople.Add(new TnaTemplateStepPerson { TemplateStepId = saved[i].Id, UserId = u });
        }
        tpl.TotalDurationDays = TnaRules.TotalDuration(Defs());
        _audit.Record("TnaTemplate", tpl.Id.ToString(), id is null ? "Created TnA template" : "Edited TnA template", id is null ? "CREATE" : "UPDATE", $"{name}: {chosen.Count} steps, {tpl.TotalDurationDays} days{(draft ? " (draft)" : "")}");
        await _db.SaveChangesAsync();
        this.Success(draft ? "Draft saved. It stays Incomplete until you finish it." : "Template saved");
        return RedirectToAction(nameof(TemplateView), new { id = tpl.Id });
    }

    /// <summary>"+ New step" in the template wizard: adds a step to the TnA step master list and returns it (JSON).</summary>
    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> LibraryStepAdd(string name, TnaStage stage, bool critical)
    {
        name = (name ?? "").Trim();
        if (name == "" || name.Length > 200) return BadRequest(new { error = "Enter a step name (at most 200 characters)." });
        if (await _db.TnaStepLibrary.AnyAsync(l => l.Name == name)) return BadRequest(new { error = "A step with this name already exists." });
        var seq = (await _db.TnaStepLibrary.Where(l => l.Stage == stage).MaxAsync(l => (int?)l.Seq) ?? 0) + 1;
        var l = new TnaStepLibrary { Name = name, Stage = stage, DefaultCritical = critical, Seq = seq };
        _db.TnaStepLibrary.Add(l);
        _audit.Record("TnaStepLibrary", l.Id.ToString(), "TnA step added to master list", "CREATE", $"{name} ({TnaRules.StageLabel(stage)})");
        await _db.SaveChangesAsync();
        return Json(new { id = l.Id, name = l.Name, stage = TnaRules.StageLabel(stage), stageKey = stage.ToString(), critical = l.DefaultCritical });
    }

    /// <summary>"Order Receipt" is always part of a template (the prototype locks it in the step picker).</summary>
    public static TnaStepLibrary? LockedStep(IEnumerable<TnaStepLibrary> lib)
        => lib.FirstOrDefault(l => l.Name.Equals("Order Receipt", StringComparison.OrdinalIgnoreCase)) ?? lib.OrderBy(l => l.Stage).ThenBy(l => l.Seq).FirstOrDefault();

    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> TemplateCopy(Guid id, string name)
    {
        name = (name ?? "").Trim();
        var src = await _db.TnaTemplates.Include(t => t.Steps).ThenInclude(s => s.Prereqs).Include(t => t.Steps).ThenInclude(s => s.People).AsSplitQuery().FirstOrDefaultAsync(t => t.Id == id);
        if (src is null) return NotFound();
        if (name == "" || await _db.TnaTemplates.AnyAsync(t => t.Name == name)) { this.Fail("Enter a new, unused template name."); return RedirectToAction(nameof(TemplateView), new { id }); }
        var copy = new TnaTemplate { Name = name, FactoryId = src.FactoryId, BuyerId = src.BuyerId, Status = src.Status, TotalDurationDays = src.TotalDurationDays };
        _db.TnaTemplates.Add(copy);
        var map = new Dictionary<Guid, TnaTemplateStep>();
        foreach (var s in src.Steps.OrderBy(s => s.Seq))
        {
            var n = new TnaTemplateStep { TemplateId = copy.Id, LibraryStepId = s.LibraryStepId, Seq = s.Seq, DurationDays = s.DurationDays, TeamId = s.TeamId, Critical = s.Critical, BuildAllowanceDays = s.BuildAllowanceDays };
            _db.TnaTemplateSteps.Add(n); map[s.Id] = n;
        }
        foreach (var s in src.Steps)
        {
            foreach (var p in s.Prereqs.Where(p => map.ContainsKey(p.PrerequisiteStepId))) _db.TnaTemplateStepPrereqs.Add(new TnaTemplateStepPrereq { TemplateStepId = map[s.Id].Id, PrerequisiteStepId = map[p.PrerequisiteStepId].Id });
            foreach (var p in s.People) _db.TnaTemplateStepPeople.Add(new TnaTemplateStepPerson { TemplateStepId = map[s.Id].Id, UserId = p.UserId });
        }
        _audit.Record("TnaTemplate", copy.Id.ToString(), "Copied TnA template", "CREATE", $"{src.Name} → {name}");
        await _db.SaveChangesAsync(); this.Success($"Template copied to '{name}'");
        return RedirectToAction(nameof(Templates));
    }

    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> TemplateDelete(Guid id)
    {
        var t = await _db.TnaTemplates.FirstOrDefaultAsync(x => x.Id == id); if (t is null) return NotFound();
        if (await _db.Orders.AnyAsync(o => o.TnaTemplateId == id)) { this.Fail("This template is assigned to orders and cannot be deleted."); return RedirectToAction(nameof(Templates)); }   // US-041
        _db.TnaTemplates.Remove(t); _audit.Record("TnaTemplate", id.ToString(), "Deleted TnA template", "DELETE", t.Name);
        await _db.SaveChangesAsync(); this.Success("Template deleted.");
        return RedirectToAction(nameof(Templates));
    }

    // ======================= TN-05 assign =======================
    /// <summary>Assign TnA page: pick orders for a template ("Matching orders" = this template's buyer or factory, or "All active orders"),
    /// with filters and the target-date mode (start from today / back-calculate from the delivery date).</summary>
    [RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> Assign(Guid id, string scope = "match", string? mode = null, string? q = null, Guid? buyer = null, string? season = null, Guid? pt = null, string? fac = null, string? tna = null)
    {
        var t = await LoadTemplateAsync(id);
        if (t is null) { this.Fail("This template no longer exists."); return RedirectToAction(nameof(Templates)); }
        var defs = TnaService.Defs(t.Steps);
        var dur = t.Steps.Count == 0 || TnaRules.FindLoop(defs).Count > 0 ? 0 : TnaRules.TotalDuration(defs);
        mode = mode == "DELIVERY" ? "DELIVERY" : "TODAY"; scope = scope == "all" ? "all" : "match";

        var active = ScopedOrders(_db).Where(o => o.Status == OrderStatus.Active);
        var oq = active;
        if (scope == "match" && (t.BuyerId != null || t.FactoryId != null))
            oq = oq.Where(o => (t.BuyerId != null && o.BuyerId == t.BuyerId) || (t.FactoryId != null && o.Splits.Any(s => s.FactoryId == t.FactoryId)));
        if (!string.IsNullOrWhiteSpace(q)) oq = oq.Where(o => o.OrderKey.Contains(q) || o.Style.Contains(q) || o.BuyerPo.Contains(q));
        if (buyer != null) oq = oq.Where(o => o.BuyerId == buyer);
        if (!string.IsNullOrWhiteSpace(season)) oq = oq.Where(o => o.Season == season);
        if (pt != null) oq = oq.Where(o => o.Products.Any(p => p.ProductTypeId == pt));
        if (fac == "none") oq = oq.Where(o => !o.Splits.Any()); else if (Guid.TryParse(fac, out var fid)) oq = oq.Where(o => o.Splits.Any(s => s.FactoryId == fid));
        if (tna == "yes") oq = oq.Where(o => o.TnaSteps.Any()); else if (tna == "no") oq = oq.Where(o => !o.TnaSteps.Any());

        const int cap = 500;
        var total = await oq.CountAsync();
        var orders = await oq.Include(o => o.Buyer).Include(o => o.Products).ThenInclude(p => p.ProductType).Include(o => o.PoLines).Include(o => o.Splits).ThenInclude(s => s.Factory).Include(o => o.TnaTemplate)
            .OrderBy(o => o.PoLines.Min(p => (DateOnly?)p.DeliveryDate)).ThenBy(o => o.OrderKey).Take(cap).AsSplitQuery().ToListAsync();
        var withTna = (await _db.TnaSteps.Where(s => orders.Select(o => o.Id).Contains(s.OrderId)).Select(s => s.OrderId).Distinct().ToListAsync()).ToHashSet();
        var rows = orders.Select(o =>
        {
            var first = TnaService.AssignAnchor(o, mode, dur)!.Value;
            var delivery = o.PoLines.Count == 0 ? (DateOnly?)null : o.PoLines.Min(p => p.DeliveryDate);
            var prod = o.Products.FirstOrDefault();
            return new AssignRow(o.Id, o.OrderKey, o.Buyer?.Name ?? "", o.Style, o.Season, o.BuyerPo, o.Color, prod?.ProductType?.Name ?? "", prod?.Smv, o.PoLines.Sum(p => p.OrderQty), delivery,
                string.Join(", ", o.Splits.Select(s => s.Factory?.Name).Where(n => n != null).Distinct()), first, mode == "TODAY" && delivery != null && first.AddDays(dur) > delivery,
                withTna.Contains(o.Id) ? o.TnaTemplate?.Name ?? "--" : null);
        }).ToList();

        return View(new AssignVm
        {
            Template = t, Duration = dur, Scope = scope, Mode = mode, Q = q, Buyer = buyer, Season = season, Pt = pt, Fac = fac, Tna = tna, Rows = rows, Total = total,
            Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).ToListAsync(),
            ProductTypes = await _db.Attributes.Where(a => a.Type == "PRODUCT_TYPE").OrderBy(a => a.Name).ToListAsync(),
            Factories = await ScopedFactories(_db).OrderBy(f => f.Name).ToListAsync(),
            Seasons = (await active.Where(o => o.Season != null && o.Season != "").Select(o => o.Season!).Distinct().ToListAsync()).OrderBy(x => x).ToList(),
        });
    }

    /// <summary>Assign the template to the ticked orders. Orders that already have a TnA are replaced (the page asks first);
    /// completed steps that exist in both templates keep their completed date.</summary>
    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> AssignPost(Guid templateId, Guid[] orderIds, string? mode, string? returnUrl)
    {
        if (orderIds.Length == 0) { this.Fail("Tick at least one order."); return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Assign), new { id = templateId }); }
        var scoped = await ScopedOrders(_db).Where(o => orderIds.Contains(o.Id) && o.Status == OrderStatus.Active).Select(o => o.Id).ToListAsync();
        try
        {
            var (assigned, _) = await _tna.AssignAsync(templateId, scoped, replaceExisting: true, mode == "DELIVERY" ? "DELIVERY" : "TODAY");
            this.Success($"TnA assigned to {assigned} orders");
            return RedirectToAction(nameof(Updates));
        }
        catch (RuleException ex) { this.Fail(ex.Message); return RedirectToAction(nameof(Assign), new { id = templateId }); }
    }

    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> AssignToOrders(Guid templateId, Guid[] orderIds, string? returnUrl)
    {
        if (orderIds.Length == 0) { this.Fail("Tick at least one order."); return Back(returnUrl); }
        var scoped = await ScopedOrders(_db).Where(o => orderIds.Contains(o.Id)).Select(o => o.Id).ToListAsync();
        try
        {
            var (assigned, skipped) = await _tna.AssignAsync(templateId, scoped, replaceExisting: false);
            if (skipped.Count > 0) this.Fail($"{assigned} assigned. Skipped: {string.Join("; ", skipped.Take(3))}{(skipped.Count > 3 ? "…" : "")}. Use Re-Assign on the order to replace.");
            else this.Success($"TnA assigned to {assigned} order(s).");
        }
        catch (RuleException ex) { this.Fail(ex.Message); }
        return Back(returnUrl);
    }

    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> Reassign(Guid orderId, Guid templateId)
    {
        if (!await ScopedOrders(_db).AnyAsync(o => o.Id == orderId)) return NotFound();
        try { await _tna.ReassignAsync(orderId, templateId); this.Success("TnA template assigned. Completed dates were kept."); }
        catch (RuleException ex) { this.Fail(ex.Message); }
        return RedirectToAction("Details", "Orders", new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.TnaTemplates)]
    public async Task<IActionResult> AutoUpdate(Guid orderId)
    {
        if (!await ScopedOrders(_db).AnyAsync(o => o.Id == orderId)) return NotFound();
        try { var n = await _tna.AutoUpdateAsync(orderId); this.Success(n > 0 ? $"TnA updated from the plan: {n} open step(s) moved. Completed dates were not changed." : "TnA is already in line with the plan."); }
        catch (RuleException ex) { this.Fail(ex.Message); }
        return RedirectToAction("Details", "Orders", new { id = orderId });
    }

    // ======================= TN-06 / TN-07 updates =======================
    /// <summary>Open steps of active orders in scope, with every TnA Updates filter applied (all buckets).</summary>
    private IQueryable<TnaStep> UpdatesQuery(UpdatesFilter f)
    {
        var today = Today;
        var orderIds = ScopedOrders(_db).Where(o => o.Status == OrderStatus.Active).Select(o => o.Id);
        var q = _db.TnaSteps.Where(s => orderIds.Contains(s.OrderId) && s.Status != StepStatus.Done);
        if (f.Buyer != null) q = q.Where(s => s.Order!.BuyerId == f.Buyer);
        if (!string.IsNullOrWhiteSpace(f.Style)) q = q.Where(s => s.Order!.Style == f.Style);
        if (!string.IsNullOrWhiteSpace(f.Season)) q = q.Where(s => s.Order!.Season == f.Season);
        if (!string.IsNullOrWhiteSpace(f.Po)) q = q.Where(s => s.Order!.BuyerPo == f.Po);
        if (!string.IsNullOrWhiteSpace(f.Color)) q = q.Where(s => s.Order!.Color == f.Color);
        if (!string.IsNullOrWhiteSpace(f.OrderId)) q = q.Where(s => s.Order!.OrderKey.Contains(f.OrderId));
        if (f.Critical == "true") q = q.Where(s => s.TemplateStep!.Critical); else if (f.Critical == "false") q = q.Where(s => !s.TemplateStep!.Critical);
        if (f.InProg == "yes") q = q.Where(s => s.Status == StepStatus.InProgress); else if (f.InProg == "no") q = q.Where(s => s.Status == StepStatus.NotStarted);
        if (f.Step != null) q = q.Where(s => s.TemplateStep!.LibraryStepId == f.Step);
        if (f.Team != null) q = q.Where(s => s.ResponsibleTeamId == f.Team);
        if (f.Person != null) q = q.Where(s => s.People.Any(p => p.UserId == f.Person));
        if (f.TargetFrom != null) q = q.Where(s => s.TargetDate >= f.TargetFrom);
        if (f.TargetTo != null) q = q.Where(s => s.TargetDate <= f.TargetTo);
        if (f.Prereq is "complete" or "pending")
        {
            // complete = every pre-requisite is done (or there are none); pending = at least one is still open
            q = f.Prereq == "complete"
                ? q.Where(s => !_db.TnaSteps.Any(p => p.OrderId == s.OrderId && p.Status != StepStatus.Done && s.TemplateStep!.Prereqs.Any(x => x.PrerequisiteStepId == p.TemplateStepId)))
                : q.Where(s => _db.TnaSteps.Any(p => p.OrderId == s.OrderId && p.Status != StepStatus.Done && s.TemplateStep!.Prereqs.Any(x => x.PrerequisiteStepId == p.TemplateStepId)));
        }
        return q;
    }

    private IQueryable<TnaStep> InBucket(IQueryable<TnaStep> q, string bucket)
    {
        var today = Today;
        return bucket == "Overdue" ? q.Where(s => s.TargetDate < today) : bucket == "Today" ? q.Where(s => s.TargetDate == today) : q.Where(s => s.TargetDate > today);
    }

    /// <summary>Deep links from the dashboards: ?tab=Overdue&amp;critical=true&amp;order=KEY.</summary>
    private void ApplyAliases(UpdatesFilter f)
    {
        var qs = Request.Query;
        if (qs.TryGetValue("tab", out var tab)) f.Bucket = tab.ToString();
        if (qs.TryGetValue("critical", out var cr)) f.Critical = cr.ToString();
        if (qs.TryGetValue("order", out var ok)) f.OrderId = ok.ToString();
        if (f.Bucket is not ("Overdue" or "Today" or "Upcoming")) f.Bucket = "Overdue";
    }

    private static IQueryable<TnaStep> WithPanelData(IQueryable<TnaStep> q)
        => q.Include(s => s.Order).ThenInclude(o => o!.Buyer)
            .Include(s => s.Order).ThenInclude(o => o!.Products).ThenInclude(p => p.ProductType)
            .Include(s => s.Order).ThenInclude(o => o!.PoLines)
            .Include(s => s.Order).ThenInclude(o => o!.Splits).ThenInclude(x => x.Factory)
            .Include(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep).Include(s => s.TemplateStep).ThenInclude(t => t!.Prereqs)
            .Include(s => s.ResponsibleTeam).Include(s => s.People).ThenInclude(p => p.User).AsSplitQuery();

    /// <summary>Step panels for loaded steps: their pre-requisites (with people) and whether the current user may act.</summary>
    private async Task<List<StepPanelVm>> PanelsAsync(List<TnaStep> steps, string returnUrl)
    {
        var oIds = steps.Select(s => s.OrderId).Distinct().ToList();
        var siblings = await _db.TnaSteps.Include(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep).Include(s => s.People).ThenInclude(p => p.User)
            .Where(s => oIds.Contains(s.OrderId)).AsSplitQuery().ToListAsync();
        var myTeam = Guid.TryParse(User.FindFirst("team")?.Value, out var tm) ? tm : (Guid?)null;
        var approvals = (await _db.AccountConfigs.FirstAsync()).ApprovalsEnabled;
        return steps.Select(s => new StepPanelVm
        {
            Step = s, Order = s.Order!, ReturnUrl = returnUrl, Today = Today, ApprovalsEnabled = approvals, CanAct = CanAct(s, myTeam),
            Prereqs = (s.TemplateStep?.Prereqs ?? new()).Select(p => siblings.FirstOrDefault(x => x.OrderId == s.OrderId && x.TemplateStepId == p.PrerequisiteStepId)).Where(x => x != null).Select(x => x!).OrderBy(x => x.Seq).ToList(),
        }).ToList();
    }

    public async Task<IActionResult> Updates([FromQuery] UpdatesFilter f, int page = 1, int pageSize = 20)
    {
        ApplyAliases(f);
        var today = Today;
        var baseQ = UpdatesQuery(f);
        var counts = new Dictionary<string, int>
        {
            ["Overdue"] = await baseQ.CountAsync(s => s.TargetDate < today),
            ["Today"] = await baseQ.CountAsync(s => s.TargetDate == today),
            ["Upcoming"] = await baseQ.CountAsync(s => s.TargetDate > today),
        };
        var paged = await WithPanelData(InBucket(baseQ, f.Bucket)).OrderBy(s => s.TargetDate).ThenBy(s => s.Order!.OrderKey).ThenBy(s => s.Seq).ToPagedAsync(page, pageSize);
        var rows = await PanelsAsync(paged.Items, Request.Path + Request.QueryString);

        var active = ScopedOrders(_db).Where(o => o.Status == OrderStatus.Active);
        async Task<List<string>> Distinct(System.Linq.Expressions.Expression<Func<OrderHeader, string?>> sel)
            => (await active.Select(sel).Where(x => x != null && x != "").Distinct().ToListAsync()).Select(x => x!).OrderBy(x => x).ToList();
        return View(new UpdatesVm
        {
            F = f, Counts = counts, Config = await _db.AccountConfigs.FirstAsync(),
            Page = new PagedResult<StepPanelVm> { Items = rows, Total = paged.Total, Page = paged.Page, PageSize = paged.PageSize },
            Buyers = await _db.Attributes.Where(a => a.Type == "BUYER").OrderBy(a => a.Name).ToListAsync(),
            Library = await _db.TnaStepLibrary.OrderBy(l => l.Name).ToListAsync(),
            Teams = await _db.Teams.OrderBy(t => t.Name).ToListAsync(),
            People = await _db.Users.Where(u => u.Status == UserStatus.Active && u.Name != "").OrderBy(u => u.Name).ToListAsync(),
            Styles = await Distinct(o => o.Style), Seasons = await Distinct(o => o.Season), Pos = await Distinct(o => o.BuyerPo), Colors = await Distinct(o => o.Color),
        });
    }

    /// <summary>"Export" on TnA Updates: every step of the current tab with the filters applied.</summary>
    public async Task<IActionResult> UpdatesExport([FromQuery] UpdatesFilter f)
    {
        ApplyAliases(f);
        var cfg = await _db.AccountConfigs.FirstAsync();
        var steps = await InBucket(UpdatesQuery(f), f.Bucket).Include(s => s.Order).ThenInclude(o => o!.Buyer).Include(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep)
            .Include(s => s.ResponsibleTeam).Include(s => s.People).ThenInclude(p => p.User).AsSplitQuery()
            .OrderBy(s => s.TargetDate).ThenBy(s => s.Order!.OrderKey).ThenBy(s => s.Seq).ToListAsync();
        var head = new[] { "Order Id", "Buyer", "Style", "PO", "Step", "Stage", "Critical", "Team", "People in charge", "Target", "Expected", "Date from plan", "Status", "Delay (days)", "Delay reason" };
        var rows = steps.Select(s =>
        {
            var d = Math.Max(0, TnaRules.DelayDays(s.TargetDate, null, Today));
            return new object?[] { s.Order?.OrderKey, s.Order?.Buyer?.Name, s.Order?.Style, s.Order?.BuyerPo, TnaService.StepName(s), s.TemplateStep?.LibraryStep is { } l ? TnaRules.StageLabel(l.Stage) : "",
                s.TemplateStep?.Critical == true ? "Yes" : "No", s.ResponsibleTeam?.Name, string.Join(", ", s.People.Select(p => p.User?.Name)), D(s.TargetDate), D(s.ExpectedDate), D(s.DateFromPlan),
                StatusLabel(s.Status), d > 0 ? d : null, s.DelayReason };
        });
        return Xlsx($"tna-updates-{f.Bucket.ToLower()}.xlsx", head, rows);
    }

    private static string D(DateOnly? d) => d?.ToString("dd-MM-yyyy") ?? "";
    public static string StatusLabel(StepStatus s) => s switch { StepStatus.NotStarted => "Not Started", StepStatus.InProgress => "In Progress", _ => "Done" };

    private FileContentResult Xlsx(string file, string[] head, IEnumerable<object?[]> rows)
    {
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("Sheet1");
        for (var i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        ws.Range(1, 1, 1, head.Length).Style.Font.Bold = true;
        var r = 2;
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++)
                ws.Cell(r, i + 1).Value = row[i] switch { null => ClosedXML.Excel.Blank.Value, int n => n, string s => s, var o => o.ToString() };
            r++;
        }
        ws.Columns().AdjustToContents(1, Math.Min(r, 200));
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file);
    }

    /// <summary>One step's panel on its own (the ✎ button in the order's TnA modal).</summary>
    public async Task<IActionResult> StepPanel(Guid id, string? ret)
    {
        var orderIds = ScopedOrders(_db).Select(o => o.Id);
        var s = await WithPanelData(_db.TnaSteps.Where(x => x.Id == id && orderIds.Contains(x.OrderId))).FirstOrDefaultAsync();
        if (s is null) return NotFound();
        return PartialView("_StepPanel", (await PanelsAsync(new() { s }, Url.IsLocalUrl(ret) ? ret! : "/Tna/Updates"))[0]);
    }

    /// <summary>Step owners update their own steps; merchandisers / admins can update any step in their scope.</summary>
    private bool CanAct(TnaStep s, Guid? myTeam)
    {
        if (!Me.Has(Permissions.TnaUpdate) && !Me.Has(Permissions.TnaTemplates)) return false;
        if (Me.Has("*") || Me.Has(Permissions.TnaTemplates)) return true;
        if (s.People.Any(p => p.UserId == Me.UserId)) return true;
        if (s.People.Count == 0 && (s.ResponsibleTeamId == null || s.ResponsibleTeamId == myTeam)) return true;
        return false;
    }

    private async Task<bool> MayActAsync(Guid stepId)
    {
        var orderIds = ScopedOrders(_db).Select(o => o.Id);
        var s = await _db.TnaSteps.Include(x => x.People).FirstOrDefaultAsync(x => x.Id == stepId && orderIds.Contains(x.OrderId));
        if (s is null) return false;
        return CanAct(s, Guid.TryParse(User.FindFirst("team")?.Value, out var tm) ? tm : null);
    }

    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> SetExpected(Guid id, DateOnly expected, string? delayReason, string? returnUrl)
    {
        if (!await MayActAsync(id)) return Forbid();
        try { await _tna.SetExpectedAsync(id, expected, delayReason); this.Success("Expected date saved."); }   // US-051
        catch (RuleException ex) { this.Fail(ex.Message); }
        return Back(returnUrl);
    }

    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> Start(Guid id, string? returnUrl)
    {
        if (!await MayActAsync(id)) return Forbid();
        try { await _tna.StartAsync(id); this.Success("Marked in progress."); } catch (RuleException ex) { this.Fail(ex.Message); }
        return Back(returnUrl);
    }

    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> Complete(Guid id, DateOnly? completedOn, string? returnUrl)
    {
        if (!await MayActAsync(id)) return Forbid();
        try { await _tna.CompleteAsync(id, completedOn ?? Today); this.Success("Step completed."); }   // TC-052
        catch (RuleException ex) { this.Fail(ex.Message); }
        return Back(returnUrl);
    }

    /// <summary>Step panel "Save": expected date (optional), delay reason and additional details.</summary>
    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> SaveStep(Guid id, DateOnly? expected, string? delayReason, string? notes, string? returnUrl)
    {
        if (!await MayActAsync(id)) return Forbid();
        try { await _tna.SaveDetailsAsync(id, expected, delayReason, notes); this.Success("Step updated"); }
        catch (RuleException ex) { this.Fail(ex.Message); }
        return Back(returnUrl);
    }

    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> Reopen(Guid id, string? returnUrl)
    {
        if (!await MayActAsync(id)) return Forbid();
        try { await _tna.ReopenAsync(id); this.Success("Step re-opened"); } catch (RuleException ex) { this.Fail(ex.Message); }
        return Back(returnUrl);
    }

    /// <summary>TnA Updates "Mark as complete (n)": completes the ticked steps the user may act on; steps whose pre-requisites are open are skipped.</summary>
    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> BulkComplete(Guid[] ids, string? returnUrl)
    {
        var allowed = new List<Guid>();
        foreach (var id in ids.Distinct()) if (await MayActAsync(id)) allowed.Add(id);
        if (allowed.Count == 0) { this.Fail("Tick at least one step you can update."); return Back(returnUrl); }
        var (done, skipped) = await _tna.BulkCompleteAsync(allowed, Today);
        var notAllowed = ids.Distinct().Count() - allowed.Count;
        var msg = $"{done} step(s) completed" + (skipped.Count > 0 ? $" · {skipped.Count} skipped (pre-requisite pending)" : "") + (notAllowed > 0 ? $" · {notAllowed} not yours to update" : "");
        if (done > 0) this.Success(msg); else this.Fail(msg);
        return Back(returnUrl);
    }

    /// <summary>"↻ Refresh dates from plan": copy PSD / PED from the planning board into Date from plan for all orders in scope.</summary>
    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> RefreshFromPlan(string? returnUrl)
    {
        var ids = await ScopedOrders(_db).Where(o => o.Status == OrderStatus.Active && o.TnaSteps.Any()).Select(o => o.Id).ToListAsync();
        var n = await _tna.RefreshFromPlanAsync(ids);
        if (n > 0) this.Success($"Dates from plan refreshed for {n} orders"); else this.Fail("No planned orders with a TnA");
        return Back(returnUrl);
    }

    // ======================= TN-08 approvals =======================
    public async Task<IActionResult> Approvals(string tab = "Pending Approval")
    {
        var orderIds = ScopedOrders(_db).Select(o => o.Id);
        var q = _db.ApprovalRequests.Where(a => orderIds.Contains(a.TnaStep!.OrderId));
        q = tab == "My Requests" ? q.Where(a => a.RequestedById == Me.UserId) : q.Where(a => a.Status == ApprovalStatus.Pending);
        var rows = await q.OrderByDescending(a => a.CreatedAt).Select(a => new ApprovalRow(a.Id, a.TnaStep!.TemplateStep!.LibraryStep!.Name, a.TnaStep.Order!.OrderKey, a.RequestedBy!.Name,
            a.CurrentTarget, a.RequestedTarget, a.Reason, a.Status, a.DecisionComment)).Take(200).ToListAsync();
        return View(new ApprovalsVm { Tab = tab == "My Requests" ? tab : "Pending Approval", Rows = rows, Enabled = (await _db.AccountConfigs.FirstAsync()).ApprovalsEnabled, CanDecide = Me.Has(Permissions.TnaApprove) });
    }

    [HttpPost, RequirePermission(Permissions.TnaUpdate)]
    public async Task<IActionResult> RequestChange(Guid id, DateOnly newTarget, string reason, string? returnUrl)
    {
        if (!await MayActAsync(id)) return Forbid();
        try { await _tna.RequestTargetChangeAsync(id, newTarget, reason, Me.UserId!.Value); this.Success("Request sent. An approver will review it under Approvals."); }
        catch (RuleException ex) { this.Fail(ex.Message); }
        return Back(returnUrl);
    }

    [HttpPost, RequirePermission(Permissions.TnaApprove)]
    public async Task<IActionResult> Decide(Guid id, bool approve, string? comment)
    {
        var orderIds = ScopedOrders(_db).Select(o => o.Id);
        if (!await _db.ApprovalRequests.AnyAsync(a => a.Id == id && orderIds.Contains(a.TnaStep!.OrderId))) return NotFound();
        try { await _tna.DecideAsync(id, approve, comment, Me.UserId!.Value, Me.Has("*")); this.Success(approve ? "Approved. The step's target date was updated." : "Rejected."); }
        catch (RuleException ex) { this.Fail(ex.Message); }
        return RedirectToAction(nameof(Approvals));
    }

    // ======================= TN-09 TnA board =======================
    private record BoardData(List<BoardOrder> Orders, Dictionary<string, List<(string, string)>> Options,
        Dictionary<Guid, (string Style, string Po, string Color, string? Season)> Info, Dictionary<Guid, string> Stages);

    /// <summary>Active orders in scope with a TnA, filtered like the prototype's board filter (order, delivery, buyer … colour,
    /// and step status / team / person — an order shows when any of its steps matches; other markers are dimmed).</summary>
    private async Task<BoardData> BoardDataAsync(BoardFilter f)
    {
        var today = Today;
        var orders = await ScopedOrders(_db).Where(o => o.Status == OrderStatus.Active && o.TnaSteps.Any())
            .Select(o => new { o.Id, o.OrderKey, o.BuyerId, Buyer = o.Buyer!.Name, o.Style, o.BuyerPo, o.Color, o.Season, Delivery = o.PoLines.Min(p => (DateOnly?)p.DeliveryDate) })
            .OrderBy(o => o.OrderKey).ToListAsync();
        var ids = orders.Select(o => o.Id).ToList();
        var steps = await _db.TnaSteps.Where(s => ids.Contains(s.OrderId))
            .Select(s => new { s.Id, s.OrderId, s.Seq, Name = s.TemplateStep!.LibraryStep!.Name, Stage = s.TemplateStep.LibraryStep.Stage, s.TargetDate, s.ExpectedDate, s.CompletedDate, s.Status,
                s.TemplateStep.Critical, s.ResponsibleTeamId, Team = s.ResponsibleTeam!.Name, People = s.People.Select(p => new { p.UserId, p.User!.Name }).ToList() })
            .ToListAsync();
        var byOrder = steps.GroupBy(s => s.OrderId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.Seq).ToList());
        var catOf = steps.ToDictionary(s => s.Id, s => TnaRules.Category(s.Status, s.TargetDate, s.CompletedDate, s.Critical, today));
        var stepById = steps.ToDictionary(s => s.Id);
        bool Pass(Guid id) { var s = stepById[id]; return (f.Status.Count == 0 || f.Status.Contains(catOf[id])) && (f.Team.Count == 0 || (s.ResponsibleTeamId is { } t && f.Team.Contains(t))) && (f.Person.Count == 0 || s.People.Any(p => f.Person.Contains(p.UserId))); }
        var passIds = f.StepFilter ? steps.Where(s => Pass(s.Id)).Select(s => s.Id).ToHashSet() : null;

        var shown = orders.Where(o => (string.IsNullOrWhiteSpace(f.Order) || o.OrderKey.Contains(f.Order.Trim(), StringComparison.OrdinalIgnoreCase))
            && (f.DelFrom == null || o.Delivery >= f.DelFrom) && (f.DelTo == null || o.Delivery <= f.DelTo)
            && (f.Buyer.Count == 0 || f.Buyer.Contains(o.BuyerId)) && (f.Style.Count == 0 || f.Style.Contains(o.Style)) && (f.Season.Count == 0 || (o.Season != null && f.Season.Contains(o.Season)))
            && (f.Po.Count == 0 || f.Po.Contains(o.BuyerPo)) && (f.Color.Count == 0 || f.Color.Contains(o.Color))
            && (passIds == null || byOrder.GetValueOrDefault(o.Id, new()).Any(s => passIds.Contains(s.Id))))
            .Select(o => new BoardOrder(o.Id, o.OrderKey, o.Buyer, o.Delivery, byOrder.GetValueOrDefault(o.Id, new()).Select(s => new BoardStep(s.Id, s.Name, s.TargetDate, s.ExpectedDate, s.CompletedDate, s.Status, s.Critical,
                s.Team, s.People.Select(p => p.Name).ToList(), catOf[s.Id], passIds != null && !passIds.Contains(s.Id))).ToList())).ToList();

        static List<(string, string)> Uniq(IEnumerable<string?> xs) => xs.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct().OrderBy(x => x).Select(x => (x, x)).ToList();
        var options = new Dictionary<string, List<(string, string)>>
        {
            ["buyer"] = orders.GroupBy(o => o.BuyerId).Select(g => (g.Key.ToString(), g.First().Buyer)).OrderBy(x => x.Item2).ToList(),
            ["style"] = Uniq(orders.Select(o => o.Style)),
            ["status"] = TnaRules.Categories.Select(c => (c.Key, c.Label)).ToList(),
            ["team"] = steps.Where(s => s.ResponsibleTeamId != null).GroupBy(s => s.ResponsibleTeamId!.Value).Select(g => (g.Key.ToString(), g.First().Team ?? "")).OrderBy(x => x.Item2).ToList(),
            ["person"] = steps.SelectMany(s => s.People).GroupBy(p => p.UserId).Select(g => (g.Key.ToString(), g.First().Name)).OrderBy(x => x.Item2).ToList(),
            ["season"] = Uniq(orders.Select(o => o.Season)),
            ["po"] = Uniq(orders.Select(o => o.BuyerPo)),
            ["color"] = Uniq(orders.Select(o => o.Color)),
        };
        return new BoardData(shown, options, orders.ToDictionary(o => o.Id, o => (o.Style, o.BuyerPo, o.Color, o.Season)), steps.ToDictionary(s => s.Id, s => TnaRules.StageLabel(s.Stage)));
    }

    /// <summary>The "home" position of the timeline: Weekly = two weeks back, Monthly = 1st of last month.</summary>
    public static DateOnly BoardHome(string view, DateOnly today)
        => view == "Monthly" ? new DateOnly(today.Year, today.Month, 1).AddMonths(-1) : today.AddDays(-14);

    public async Task<IActionResult> Board([FromQuery] BoardFilter f, DateOnly? from, string view = "Weekly", int page = 1, int pageSize = 20)
    {
        if (view != "Monthly") view = "Weekly";
        var data = await BoardDataAsync(f);
        return View(new TnaBoardVm
        {
            From = from ?? BoardHome(view, Today), View = view, F = f, Today = Today, Options = data.Options,
            Page = data.Orders.ToList().ToPaged(page, pageSize),
        });
    }

    /// <summary>"⇪ Export" on the TnA Board: one row per step of every order the filter shows.</summary>
    public async Task<IActionResult> BoardExport([FromQuery] BoardFilter f)
    {
        var data = await BoardDataAsync(f);
        var head = new[] { "Order Id", "Buyer", "Style", "PO", "Delivery", "Step", "Stage", "Critical", "Team", "People in charge", "Target", "Expected", "Completed", "Status" };
        var rows = data.Orders.SelectMany(o => o.Steps.Select(s => new object?[] { o.Key, o.Buyer, data.Info[o.Id].Style, data.Info[o.Id].Po, D(o.Delivery), s.Name, data.Stages[s.Id],
            s.Critical ? "Yes" : "No", s.Team, string.Join(", ", s.People), D(s.Target), D(s.Expected), D(s.Completed), TnaRules.Categories.First(c => c.Key == s.Cat).Label }));
        return Xlsx("tna-board.xlsx", head, rows);
    }

    /// <summary>TN-09: all steps of one order (modal body) with summary, progress and Start / Complete / Re-open / ✎ actions.</summary>
    public async Task<IActionResult> OrderSteps(Guid id, Guid? hl, string? ret)
    {
        var o = await ScopedOrders(_db).Include(x => x.PoLines).Include(x => x.TnaSteps).ThenInclude(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep)
            .Include(x => x.TnaSteps).ThenInclude(s => s.TemplateStep).ThenInclude(t => t!.Prereqs)
            .Include(x => x.TnaSteps).ThenInclude(s => s.ResponsibleTeam).Include(x => x.TnaSteps).ThenInclude(s => s.People).ThenInclude(p => p.User)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (o is null) return NotFound();
        var myTeam = Guid.TryParse(User.FindFirst("team")?.Value, out var tm) ? tm : (Guid?)null;
        var steps = o.TnaSteps.OrderBy(s => s.Seq).ToList();
        bool PreDone(TnaStep s) => (s.TemplateStep?.Prereqs ?? new()).All(p => steps.FirstOrDefault(x => x.TemplateStepId == p.PrerequisiteStepId) is not { } x || x.Status == StepStatus.Done);
        return PartialView("_OrderSteps", new OrderStepsVm
        {
            Order = o, Qty = o.PoLines.Sum(p => p.OrderQty), Delivery = o.PoLines.Count == 0 ? null : o.PoLines.Min(p => p.DeliveryDate),
            Rows = steps.Select(s => (s, PreDone(s), CanAct(s, myTeam))).ToList(),
            Slight = (await _db.AccountConfigs.FirstAsync()).TnaSlightMajorDays, Today = Today, Highlight = hl, ReturnUrl = Url.IsLocalUrl(ret) ? ret! : "/Tna/Board",
        });
    }

    private IActionResult Back(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Updates));
}

// ======================= OU-09 audit log =======================
public class AuditVm
{
    public PagedResult<AuditLog> Page { get; set; } = new();
    public string? ActionType { get; set; }
    public string? Order { get; set; }
    public string? User { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<string> ActionTypes { get; set; } = new();
}

[RequirePermission(Permissions.AuditView)]
public class AuditController : AppController
{
    private readonly LineLoomDbContext _db;
    public AuditController(LineLoomDbContext db) => _db = db;

    public async Task<IActionResult> Index(string? actionType, string? order, string? user, DateOnly? from, DateOnly? to, int page = 1, int pageSize = 50)
    {
        var q = _db.AuditLogs.AsQueryable();   // read-only: there is no write path from the UI
        if (!string.IsNullOrWhiteSpace(actionType)) q = q.Where(a => a.ActionType == actionType);
        if (!string.IsNullOrWhiteSpace(order)) q = q.Where(a => a.OrderKey != null && a.OrderKey.Contains(order));
        if (!string.IsNullOrWhiteSpace(user)) q = q.Where(a => a.UserName != null && a.UserName.Contains(user));
        if (from != null) { var f = from.Value.ToDateTime(TimeOnly.MinValue); q = q.Where(a => a.At >= f); }
        if (to != null) { var t = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue); q = q.Where(a => a.At < t); }
        return View(new AuditVm
        {
            Page = await q.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).ToPagedAsync(page, pageSize),
            ActionType = actionType, Order = order, User = user, From = from, To = to,
            ActionTypes = await _db.AuditLogs.Select(a => a.ActionType).Distinct().OrderBy(a => a).ToListAsync(),
        });
    }
}
