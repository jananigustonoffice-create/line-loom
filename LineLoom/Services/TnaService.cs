using LineLoom.Data;
using LineLoom.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LineLoom.Services;

public class RuleException : Exception
{
    public RuleException(string message) : base(message) { }
}

public class TnaService
{
    private readonly LineLoomDbContext _db;
    private readonly AuditService _audit;
    public TnaService(LineLoomDbContext db, AuditService audit) { _db = db; _audit = audit; }

    /// <summary>Rule inputs for template steps; the steps must be loaded with their Prereqs.</summary>
    public static List<TnaRules.StepDef> Defs(IEnumerable<TnaTemplateStep> steps)
        => steps.Select(s => new TnaRules.StepDef(s.Id, s.DurationDays, s.Prereqs.Select(p => p.PrerequisiteStepId).ToList(), s.Critical)).ToList();

    /// <summary>A template with its steps, their pre-requisites and people in charge.</summary>
    public IQueryable<TnaTemplate> TemplatesWithSteps()
        => _db.TnaTemplates.Include(t => t.Steps).ThenInclude(s => s.Prereqs).Include(t => t.Steps).ThenInclude(s => s.People).AsSplitQuery();

    /// <summary>TN-05 / TN-R1: copy a template's steps onto orders with target dates = anchor + cumulative durations.</summary>
    /// <param name="mode">How target dates are anchored: null = the order date (legacy Orders-list assign),
    /// "TODAY" = start from today, "DELIVERY" = back-calculate so the TnA ends 3 days before the delivery date.</param>
    public async Task<(int assigned, List<string> skipped)> AssignAsync(Guid templateId, IEnumerable<Guid> orderIds, bool replaceExisting, string? mode = null)
    {
        var tpl = await TemplatesWithSteps().FirstOrDefaultAsync(t => t.Id == templateId)
            ?? throw new RuleException("Template not found.");
        if (tpl.Status != TemplateStatus.Complete) throw new RuleException("Only completed templates can be assigned.");
        if (tpl.Steps.Count == 0) throw new RuleException("The template has no steps.");

        var orders = await _db.Orders.Include(o => o.PoLines).Include(o => o.TnaSteps).ThenInclude(s => s.TemplateStep).Where(o => orderIds.Contains(o.Id)).ToListAsync();
        var skipped = new List<string>();
        var defs = Defs(tpl.Steps);
        var total = TnaRules.TotalDuration(defs);
        var assigned = 0;
        foreach (var o in orders)
        {
            if (o.TnaSteps.Count > 0 && !replaceExisting) { skipped.Add($"{o.OrderKey} already has TnA"); continue; }
            await ReplaceStepsAsync(o, tpl, defs, "Assigned TnA template", AssignAnchor(o, mode, total));
            assigned++;
        }
        await _db.SaveChangesAsync();
        return (assigned, skipped);
    }

    /// <summary>First target date for an assignment (see <see cref="AssignAsync"/>); null = the order date.</summary>
    public static DateOnly? AssignAnchor(OrderHeader o, string? mode, int totalDays)
    {
        var today = Clock.Today;
        if (mode == "TODAY") return today;
        if (mode == "DELIVERY")
        {
            var delivery = o.PoLines.Select(p => (DateOnly?)p.DeliveryDate).Min();
            return delivery is { } d ? d.AddDays(-totalDays - 3) : today;
        }
        return null;
    }

    /// <summary>OR-10 Re-Assign: swap the template. Completed steps keep their completed date (US-043).</summary>
    public async Task ReassignAsync(Guid orderId, Guid templateId)
    {
        var tpl = await TemplatesWithSteps().FirstOrDefaultAsync(t => t.Id == templateId) ?? throw new RuleException("Template not found.");
        var o = await _db.Orders.Include(x => x.PoLines).Include(x => x.TnaSteps).ThenInclude(s => s.TemplateStep).FirstOrDefaultAsync(x => x.Id == orderId) ?? throw new RuleException("Order not found.");
        await ReplaceStepsAsync(o, tpl, Defs(tpl.Steps), "Re-assigned TnA template");
        await _db.SaveChangesAsync();
    }

    private async Task ReplaceStepsAsync(OrderHeader o, TnaTemplate tpl, List<TnaRules.StepDef> defs, string action, DateOnly? anchorOverride = null)
    {
        var cfg = await _db.AccountConfigs.FirstAsync();
        var anchor = anchorOverride ?? o.PoLines.Where(p => p.OrderDate != null).Select(p => p.OrderDate!.Value).DefaultIfEmpty(DateOnly.FromDateTime(DateTime.Today)).Min();
        var targets = TnaRules.TargetDates(defs, anchor);

        var oldByLibrary = o.TnaSteps.ToList();
        _db.TnaSteps.RemoveRange(oldByLibrary);
        foreach (var ts in tpl.Steps.OrderBy(s => s.Seq))
        {
            var step = new TnaStep { OrderId = o.Id, TemplateStepId = ts.Id, Seq = ts.Seq, ResponsibleTeamId = ts.TeamId, TargetDate = targets[ts.Id] };
            // keep completed work when swapping templates: match on the library step
            var done = oldByLibrary.FirstOrDefault(old => old.CompletedDate != null && old.TemplateStep != null && old.TemplateStep.LibraryStepId == ts.LibraryStepId);
            if (done is not null) { step.CompletedDate = done.CompletedDate; step.Status = StepStatus.Done; step.ExpectedDate = done.ExpectedDate; }
            _db.TnaSteps.Add(step);
            foreach (var person in ts.People) _db.TnaStepPeople.Add(new TnaStepPerson { TnaStepId = step.Id, UserId = person.UserId });   // people in charge come from the template
        }
        o.TnaTemplateId = tpl.Id;
        if (o.TnaNo is null) o.TnaNo = await NextTnaNoAsync();
        _audit.Record("TnA", o.Id.ToString(), action, "TNA_ASSIGN", $"Template '{tpl.Name}', {tpl.Steps.Count} steps, anchor {anchor:dd-MM-yyyy}, config target mode {cfg.TnaTargetMode}", o);
    }

    /// <summary>Step panel "Save": expected date, delay reason and the free-text additional details (notes for the team).
    /// A completed step keeps its dates; only its notes can change.</summary>
    public async Task SaveDetailsAsync(Guid stepId, DateOnly? expected, string? delayReason, string? notes)
    {
        var s = await LoadStep(stepId);
        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (notes?.Length > 2000) throw new RuleException("Additional details can be at most 2000 characters.");
        delayReason = string.IsNullOrWhiteSpace(delayReason) ? null : delayReason.Trim();
        if (s.Status == StepStatus.Done && (expected != s.ExpectedDate || delayReason != s.DelayReason))
            throw new RuleException("A completed step's dates cannot be changed. Re-open it first.");
        if (expected > s.TargetDate && delayReason is null)
            throw new RuleException("A delay reason is required when the expected date is after the target date.");   // US-051
        var before = new { s.ExpectedDate, s.DelayReason, s.AdditionalDetails };
        s.ExpectedDate = expected; s.DelayReason = delayReason; s.AdditionalDetails = notes;
        _audit.Record("TnaStep", s.Id.ToString(), before.ExpectedDate != expected ? "Changed expected date" : "Updated step details", "TNA_UPDATE",
            $"{StepName(s)}: expected {before.ExpectedDate:dd-MM-yyyy} → {expected:dd-MM-yyyy}", s.Order, before, new { s.ExpectedDate, s.DelayReason, s.AdditionalDetails });
        await _db.SaveChangesAsync();
    }

    /// <summary>Undo a completion: the step goes back to In progress and loses its completed date.</summary>
    public async Task ReopenAsync(Guid stepId)
    {
        var s = await LoadStep(stepId);
        if (s.Status != StepStatus.Done) throw new RuleException("Only a completed step can be re-opened.");
        var was = s.CompletedDate;
        s.Status = StepStatus.InProgress; s.CompletedDate = null;
        _audit.Record("TnaStep", s.Id.ToString(), "Step re-opened", "TNA_UPDATE", $"{StepName(s)} (was completed {was:dd-MM-yyyy})", s.Order);
        await _db.SaveChangesAsync();
    }

    /// <summary>Bulk "Mark as complete": steps are taken in order (so a pre-requisite completed in the same batch counts);
    /// steps whose pre-requisites are still open are skipped.</summary>
    public async Task<(int done, List<string> skipped)> BulkCompleteAsync(IReadOnlyCollection<Guid> stepIds, DateOnly completedOn)
    {
        var steps = await _db.TnaSteps.Include(x => x.Order).Include(x => x.TemplateStep).ThenInclude(t => t!.LibraryStep)
            .Where(x => stepIds.Contains(x.Id) && x.Status != StepStatus.Done).ToListAsync();
        var orderIds = steps.Select(s => s.OrderId).Distinct().ToList();
        var siblings = await _db.TnaSteps.Where(x => orderIds.Contains(x.OrderId)).Select(x => new { x.Id, x.OrderId, x.TemplateStepId, x.Status }).ToListAsync();
        var doneNow = siblings.Where(x => x.Status == StepStatus.Done).Select(x => (x.OrderId, x.TemplateStepId)).ToHashSet();
        var tsIds = steps.Select(s => s.TemplateStepId).Distinct().ToList();
        var prereqs = (await _db.TnaTemplateStepPrereqs.Where(p => tsIds.Contains(p.TemplateStepId)).ToListAsync()).ToLookup(p => p.TemplateStepId, p => p.PrerequisiteStepId);
        var present = siblings.Select(x => (x.OrderId, x.TemplateStepId)).ToHashSet();
        int n = 0; var skipped = new List<string>();
        foreach (var s in steps.OrderBy(s => s.OrderId).ThenBy(s => s.Seq))
        {
            var ok = prereqs[s.TemplateStepId].All(p => !present.Contains((s.OrderId, p)) || doneNow.Contains((s.OrderId, p)));
            if (!ok) { skipped.Add($"{s.Order?.OrderKey} · {StepName(s)}"); continue; }
            s.Status = StepStatus.Done; s.CompletedDate = completedOn; doneNow.Add((s.OrderId, s.TemplateStepId)); n++;
            _audit.Record("TnaStep", s.Id.ToString(), "Marked complete", "TNA_UPDATE", $"{StepName(s)} completed {completedOn:dd-MM-yyyy} (bulk)", s.Order);
        }
        await _db.SaveChangesAsync();
        return (n, skipped);
    }

    /// <summary>"Refresh dates from plan": copy PSD / PED (PCD = PSD − 2) from the planning board into Date from plan
    /// for every given order that is planned. Target, expected and completed dates are not touched. Returns the orders refreshed.</summary>
    public async Task<int> RefreshFromPlanAsync(IReadOnlyCollection<Guid> orderIds)
    {
        var plan = await _db.Strips.Where(s => orderIds.Contains(s.Opl!.OrderId)).GroupBy(s => s.Opl!.OrderId)
            .Select(g => new { OrderId = g.Key, Psd = g.Min(s => s.StartDate), Ped = g.Max(s => s.EndDate) }).ToListAsync();
        if (plan.Count == 0) return 0;
        var planned = plan.Select(p => p.OrderId).ToList();
        var steps = await _db.TnaSteps.Include(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep).Where(s => planned.Contains(s.OrderId)).ToListAsync();
        var byOrder = plan.ToDictionary(p => p.OrderId);
        foreach (var s in steps)
        {
            var p = byOrder[s.OrderId];
            s.DateFromPlan = s.TemplateStep?.LibraryStep?.Anchor switch { "PSD" => p.Psd, "PED" => p.Ped, "PCD" => p.Psd.AddDays(-2), _ => s.DateFromPlan };
        }
        var n = steps.Select(s => s.OrderId).Distinct().Count();
        _audit.Record("TnA", null, "TnA refreshed from plan", "TNA_UPDATE", $"{n} orders");
        await _db.SaveChangesAsync();
        return n;
    }

    public async Task SetExpectedAsync(Guid stepId, DateOnly expected, string? delayReason)
    {
        var s = await LoadStep(stepId);
        if (s.Status == StepStatus.Done) throw new RuleException("A completed step cannot be changed.");
        if (expected > s.TargetDate && string.IsNullOrWhiteSpace(delayReason))
            throw new RuleException("A delay reason is required when the expected date is after the target date.");   // US-051
        var before = new { s.ExpectedDate, s.DelayReason };
        s.ExpectedDate = expected; s.DelayReason = string.IsNullOrWhiteSpace(delayReason) ? null : delayReason.Trim();
        _audit.Record("TnaStep", s.Id.ToString(), "Changed expected date", "TNA_UPDATE",
            $"{StepName(s)}: expected {before.ExpectedDate:dd-MM-yyyy} → {expected:dd-MM-yyyy}", s.Order, before, new { s.ExpectedDate, s.DelayReason });
        await _db.SaveChangesAsync();
    }

    public async Task StartAsync(Guid stepId)
    {
        var s = await LoadStep(stepId);
        if (s.Status == StepStatus.Done) throw new RuleException("The step is already complete.");
        s.Status = StepStatus.InProgress;
        _audit.Record("TnaStep", s.Id.ToString(), "Marked in progress", "TNA_UPDATE", StepName(s), s.Order);
        await _db.SaveChangesAsync();
    }

    /// <summary>TC-052: a step can complete only when all its pre-requisites are complete.</summary>
    public async Task CompleteAsync(Guid stepId, DateOnly completedOn)
    {
        var s = await LoadStep(stepId);
        if (s.Status == StepStatus.Done) throw new RuleException("The step is already complete.");
        var preIds = await _db.TnaTemplateStepPrereqs.Where(p => p.TemplateStepId == s.TemplateStepId).Select(p => p.PrerequisiteStepId).ToListAsync();
        if (preIds.Count > 0)
        {
            var open = await _db.TnaSteps.Include(x => x.TemplateStep).ThenInclude(t => t!.LibraryStep)
                .Where(x => x.OrderId == s.OrderId && preIds.Contains(x.TemplateStepId) && x.Status != StepStatus.Done).ToListAsync();
            if (open.Count > 0)
                throw new RuleException($"Pre-requisite step{(open.Count > 1 ? "s" : "")} {string.Join(", ", open.Select(p => $"'{StepName(p)}'"))} {(open.Count > 1 ? "are" : "is")} not complete yet.");
        }
        s.CompletedDate = completedOn; s.Status = StepStatus.Done;
        _audit.Record("TnaStep", s.Id.ToString(), "Marked complete", "TNA_UPDATE", $"{StepName(s)} completed {completedOn:dd-MM-yyyy}", s.Order);
        await _db.SaveChangesAsync();
    }

    /// <summary>Next Order TnA number from the database sequence (never reused). EF cannot run NEXT VALUE FOR inside its generated subquery, so this uses a plain command.</summary>
    private async Task<int> NextTnaNoAsync()
    {
        var conn = _db.Database.GetDbConnection();
        var wasClosed = conn.State != System.Data.ConnectionState.Open;
        if (wasClosed) await conn.OpenAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT NEXT VALUE FOR TnaNoSeq";
            cmd.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        finally { if (wasClosed) await conn.CloseAsync(); }
    }

    private async Task<TnaStep> LoadStep(Guid id) =>
        await _db.TnaSteps.Include(x => x.Order).Include(x => x.TemplateStep).ThenInclude(t => t!.LibraryStep).FirstOrDefaultAsync(x => x.Id == id)
        ?? throw new RuleException("Step not found.");

    /// <summary>
    /// Date from plan (TN-R1): PSD = first strip start, PED = last strip end (PCD = PSD − 2 days) go onto the steps anchored to them.
    /// Only when the account rule is "Automatic". Called after every plan change on an order.
    /// </summary>
    public async Task ApplyDateFromPlanAsync(Guid orderId)
    {
        var cfg = await _db.AccountConfigs.FirstAsync();
        if (cfg.DateFromPlanMode != "Automatic") return;
        var steps = await _db.TnaSteps.Include(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep).Where(s => s.OrderId == orderId).ToListAsync();
        if (steps.Count == 0) return;
        var (psd, ped) = await PlanDatesAsync(orderId);
        foreach (var s in steps)
            s.DateFromPlan = s.TemplateStep?.LibraryStep?.Anchor switch { "PSD" => psd, "PED" => ped, "PCD" => psd?.AddDays(-2), _ => s.DateFromPlan };
        await _db.SaveChangesAsync();
    }

    private async Task<(DateOnly? psd, DateOnly? ped)> PlanDatesAsync(Guid orderId)
    {
        var strips = await _db.Strips.Where(s => s.Opl!.OrderId == orderId).Select(s => new { s.StartDate, s.EndDate }).ToListAsync();
        return strips.Count == 0 ? (null, null) : (strips.Min(s => s.StartDate), strips.Max(s => s.EndDate));
    }

    /// <summary>OR-10 Auto Update (TC-055): refresh date-from-plan, then move the expected dates of open steps by the same shift. Completed dates never change.</summary>
    public async Task<int> AutoUpdateAsync(Guid orderId)
    {
        var o = await _db.Orders.FirstOrDefaultAsync(x => x.Id == orderId) ?? throw new RuleException("Order not found.");
        var steps = await _db.TnaSteps.Include(s => s.TemplateStep).ThenInclude(t => t!.LibraryStep).Where(s => s.OrderId == orderId).ToListAsync();
        if (steps.Count == 0) throw new RuleException("This order has no TnA assigned.");
        var (psd, ped) = await PlanDatesAsync(orderId);
        if (psd is null) throw new RuleException("The order is not planned on any line yet, so there is no plan to update from.");
        foreach (var s in steps)
            s.DateFromPlan = s.TemplateStep?.LibraryStep?.Anchor switch { "PSD" => psd, "PED" => ped, "PCD" => psd.Value.AddDays(-2), _ => s.DateFromPlan };
        var anchorStep = steps.FirstOrDefault(s => s.TemplateStep?.LibraryStep?.Anchor == "PSD" && s.DateFromPlan != null);
        var shift = anchorStep is null ? 0 : anchorStep.DateFromPlan!.Value.DayNumber - anchorStep.TargetDate.DayNumber;
        var moved = 0;
        foreach (var s in steps.Where(s => s.Status != StepStatus.Done && shift != 0))
        { s.ExpectedDate = s.TargetDate.AddDays(shift); moved++; }
        _audit.Record("TnA", orderId.ToString(), "Auto-updated TnA from plan", "TNA_UPDATE", $"PSD {psd:dd-MM-yyyy}, PED {ped:dd-MM-yyyy}; shift {shift:+#;-#;0} d; {moved} open step(s) moved", o);
        await _db.SaveChangesAsync();
        return moved;
    }

    // ------------------------------------------------------------------ TN-08 approvals
    /// <summary>A step owner who wants to move a critical step's target date raises a request; an approver decides.</summary>
    public async Task<ApprovalRequest> RequestTargetChangeAsync(Guid stepId, DateOnly newTarget, string reason, Guid requestedBy)
    {
        var cfg = await _db.AccountConfigs.FirstAsync();
        if (!cfg.ApprovalsEnabled) throw new RuleException("Approvals are switched off in Config Setup.");
        var s = await LoadStep(stepId);
        if (s.TemplateStep?.Critical != true) throw new RuleException("Only critical steps need an approval to move their target date.");
        if (s.Status == StepStatus.Done) throw new RuleException("A completed step's target date cannot be changed.");
        if (newTarget == s.TargetDate) throw new RuleException("The new target date is the same as the current one.");
        if (string.IsNullOrWhiteSpace(reason)) throw new RuleException("Give a reason for the change.");
        if (await _db.ApprovalRequests.AnyAsync(a => a.TnaStepId == stepId && a.Status == ApprovalStatus.Pending)) throw new RuleException("A request for this step is already waiting for approval.");
        var req = new ApprovalRequest { TnaStepId = stepId, RequestedById = requestedBy, CurrentTarget = s.TargetDate, RequestedTarget = newTarget, Reason = reason.Trim() };
        _db.ApprovalRequests.Add(req);
        _audit.Record("Approval", req.Id.ToString(), "Requested target date change", "TNA_APPROVAL", $"{StepName(s)}: {s.TargetDate:dd-MM-yyyy} → {newTarget:dd-MM-yyyy} ({reason.Trim()})", s.Order);
        await _db.SaveChangesAsync();
        return req;
    }

    public async Task DecideAsync(Guid requestId, bool approve, string? comment, Guid decidedBy, bool canDecideOwn)
    {
        var a = await _db.ApprovalRequests.Include(x => x.TnaStep).ThenInclude(s => s!.Order).Include(x => x.TnaStep).ThenInclude(s => s!.TemplateStep).ThenInclude(t => t!.LibraryStep)
            .FirstOrDefaultAsync(x => x.Id == requestId) ?? throw new RuleException("Request not found.");
        if (a.Status != ApprovalStatus.Pending) throw new RuleException("This request has already been decided.");
        if (a.RequestedById == decidedBy && !canDecideOwn) throw new RuleException("You cannot approve or reject your own request.");
        if (!approve && string.IsNullOrWhiteSpace(comment)) throw new RuleException("Add a comment when rejecting.");
        var s = a.TnaStep!;
        a.Status = approve ? ApprovalStatus.Approved : ApprovalStatus.Rejected; a.DecidedById = decidedBy; a.DecidedAt = DateTime.UtcNow; a.DecisionComment = comment?.Trim();
        if (approve)
        {
            if (s.Status == StepStatus.Done) throw new RuleException("The step was completed meanwhile; the target date can no longer change.");
            s.TargetDate = a.RequestedTarget;
        }
        _audit.Record("Approval", a.Id.ToString(), approve ? "Approved target date change" : "Rejected target date change", "TNA_APPROVAL",
            $"{StepName(s)}: {a.CurrentTarget:dd-MM-yyyy} → {a.RequestedTarget:dd-MM-yyyy}{(string.IsNullOrWhiteSpace(comment) ? "" : $" ({comment.Trim()})")}", s.Order);
        await _db.SaveChangesAsync();
    }

    public static string StepName(TnaStep s) => s.TemplateStep?.LibraryStep?.Name ?? "Step";
}
