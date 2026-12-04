using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

/// <summary>API errors are { code, message, details } with 400 / 403 / 404 / 409 (version conflict) / 422 (business rule).</summary>
public class ApiErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext c)
    {
        (int status, string code, string msg)? e = c.Exception switch
        {
            PlanException p => (p.Status, p.Code, p.Message),
            RuleException r => (422, "RULE_BROKEN", r.Message),
            DbUpdateConcurrencyException => (409, "PLAN_CHANGED", "The plan changed since you loaded it. Refresh the board and try again."),
            _ => null,
        };
        if (e is null) return;
        c.HttpContext.RequestServices.GetRequiredService<ILogger<ApiErrorsAttribute>>().LogWarning(c.Exception, "API {Method} {Path} -> {Status}", c.HttpContext.Request.Method, c.HttpContext.Request.Path, e.Value.status);
        c.Result = new ObjectResult(new { code = e.Value.code, message = e.Value.msg, details = (object?)null }) { StatusCode = e.Value.status };
        c.ExceptionHandled = true;
    }
}

public record PlanBody(Guid? OplId, Guid? LineId, DateOnly? StartDate, int? Qty, int? LineVersion, Dictionary<Guid, int>? Versions);
public record MoveBody(Guid LineId, DateOnly StartDate, int? Qty, Dictionary<Guid, int>? Versions);
public record SplitBody(int FirstQty, Guid? TargetLineId, Dictionary<Guid, int>? Versions);
public record MergeBody(List<Guid> StripIds, Dictionary<Guid, int>? Versions);
public record ShiftBody(int Days, string? Direction, Dictionary<Guid, int>? Versions);
public record UnloadBody(int? Qty, Dictionary<Guid, int>? Versions);
public record VersionsBody(Dictionary<Guid, int>? Versions);
public record LcBody(Guid? LearningCurveId, Dictionary<Guid, int>? Versions);
public record NoteBody(string? Note, Dictionary<Guid, int>? Versions);
public record EffBody(string Kind, decimal? Value, Dictionary<Guid, int>? Versions);   // kind: "order" or "override"; null value resets
public record PreviewBody(Guid? OplId, Guid? StripId, Guid LineId, DateOnly StartDate);
public record CalendarBody(DateOnly From, DateOnly To, decimal? Hours, int? Operators, int? QualityInspectors, int? Ironmen, int? Helpers, string? Note,
    bool IncludeNonWorking, bool IncludeHolidays, bool ResetHours, bool ResetOperators, bool ResetAll, Dictionary<Guid, int>? Versions);

[ApiController, ApiErrors, Route("api/v1")]
public class PlanningApiController : ControllerBase
{
    private readonly PlanningService _plan;
    private readonly LineLoomDbContext _db;
    public PlanningApiController(PlanningService plan, LineLoomDbContext db) { _plan = plan; _db = db; }

    private static Guid[] Ids(string? csv) => (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Guid.Parse).ToArray();
    private IActionResult Out(PlanOutcome o) => Ok(new { message = o.Message, lineVersions = o.LineVersions, warnings = o.Warnings });

    // ------------------------------------------------------------ reads
    [HttpGet("boards/line-level")]
    public async Task<IActionResult> LineLevel(string? factoryIds, DateOnly? from, int days = 63, int page = 1, int pageSize = 50, string? lineIds = null)
        => Ok(await _plan.GetBoardAsync(Ids(factoryIds), from ?? Clock.Today.AddDays(-7), days, page, pageSize, Ids(lineIds)));

    [HttpGet("boards/line-level/search")]
    public async Task<IActionResult> Search(string field = "order", string q = "") => Ok(await _plan.SearchStripsAsync(field, q));

    [HttpGet("boards/line-level/export")]
    public async Task<IActionResult> Export(string? factoryIds, string? lineIds, string? order, [FromQuery] List<Guid>? buyer, [FromQuery] List<string>? style, [FromQuery] List<string>? otype,
        [FromQuery] List<string>? po, DateOnly? delFrom, DateOnly? delTo, [FromQuery] List<string>? tna, [FromQuery] List<string>? issue)
        => File(await _plan.ExportBoardAsync(Ids(factoryIds), Ids(lineIds), new PlanningService.BoardExportFilter(order, buyer, style, otype, po, delFrom, delTo, tna, issue)),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "line-level-board.xlsx");

    [HttpPost("boards/sync"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Sync() { var n = await _plan.SyncBoardAsync(); return Ok(new { message = n > 0 ? $"Board is up to date · {n} updated order(s) acknowledged" : "Board is up to date" }); }

    [HttpGet("boards/line-level/order-list")]
    public async Task<IActionResult> OrderList(string tab = "TNA_COMPLETED", string? factoryIds = null) => Ok(await _plan.GetOrderListAsync(tab, Ids(factoryIds)));

    [HttpGet("boards/high-level")]
    public async Task<IActionResult> HighLevel(DateOnly? from, string view = "Weekly", string? clusterIds = null, string? factoryIds = null)
        => Ok(await _plan.GetHighLevelAsync(from ?? (view == "Monthly" ? new DateOnly(Clock.Today.Year, Clock.Today.Month, 1) : Clock.Today), view, Ids(clusterIds), Ids(factoryIds)));

    [HttpGet("boards/high-level/capacity")]
    public async Task<IActionResult> Capacity(Guid factoryId, DateOnly from, string? lineIds = null) => Ok(await _plan.GetCapacityDetailAsync(factoryId, Ids(lineIds), from));

    [HttpPost("boards/high-level/refresh")]
    public async Task<IActionResult> HighLevelRefresh() { await _plan.RefreshHighLevelAsync(); return Ok(new { message = "High level board refreshed" }); }

    // ------------------------------------------------------------ process boards (OR-11)
    [HttpGet("process-boards/orders")]
    public async Task<IActionResult> ProcessOrders(DateOnly from, int days = 56, string? factoryIds = null, string? buyerIds = null, string? order = null, int page = 1)
        => Ok(await _plan.GetProcessOrdersAsync(from, days, Ids(factoryIds), Ids(buyerIds), order, page));

    [HttpGet("process-boards/{process}")]
    public async Task<IActionResult> ProcessBoard(string process, DateOnly from, int days = 56, string? factoryIds = null, string? buyerIds = null, string? order = null)
        => Ok(await _plan.GetProcessBoardAsync(process, from, days, Ids(factoryIds), Ids(buyerIds), order));

    public record ProcOverrideBody(int? ResourceNo, int? Shift);

    [HttpPut("process-boards/{process}/strips/{stripId:guid}"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> ProcessMove(string process, Guid stripId, [FromBody] ProcOverrideBody b)
    { await _plan.SetProcessOverrideAsync(process, stripId, b.ResourceNo, b.Shift, reset: false); return Ok(new { message = "Process strip updated" }); }

    [HttpDelete("process-boards/{process}/strips/{stripId:guid}"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> ProcessReset(string process, Guid stripId)
    { await _plan.SetProcessOverrideAsync(process, stripId, null, null, reset: true); return Ok(new { message = "Process strip reset to plan" }); }

    [HttpGet("tasks")] public async Task<IActionResult> Tasks() => Ok(await _plan.GetTasksAsync());
    [HttpGet("strips/{id:guid}/planned-numbers")] public async Task<IActionResult> Numbers(Guid id) => Ok(await _plan.GetPlannedNumbersAsync(id));
    [HttpGet("opls/{id:guid}/details")] public async Task<IActionResult> OplDetails(Guid id) => Ok(await _plan.GetOplDetailsAsync(id));
    [HttpGet("opls/{id:guid}/progress")] public async Task<IActionResult> OplProgress(Guid id) => Ok(await _plan.GetOplProgressAsync(id));
    [HttpGet("orders/{id:guid}/materials")] public async Task<IActionResult> Materials(Guid id) => Ok(await _plan.GetMaterialsAsync(id));

    [HttpGet("learning-curves")]
    public async Task<IActionResult> Curves()
        => Ok((await _db.LearningCurves.Include(c => c.Days).OrderBy(c => c.Name).ToListAsync()).Select(c => new { c.Id, c.Name, days = c.Days.OrderBy(d => d.DayNo).Select(d => d.EfficiencyPct) }));

    [HttpGet("lines/{id:guid}/calendar")]
    public async Task<IActionResult> Calendar(Guid id, DateOnly from, DateOnly to) => Ok(await _plan.GetCalendarAsync(id, from, to));

    [HttpPost("strips/preview")]
    public async Task<IActionResult> Preview([FromBody] PreviewBody b) => Ok(await _plan.PreviewAsync(b.OplId, b.StripId, b.LineId, b.StartDate));

    // ------------------------------------------------------------ plan-changing actions (need planning.edit)
    [HttpPost("strips"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> PlanOpl([FromBody] PlanBody b)
    {
        if (b.OplId is null || b.LineId is null || b.StartDate is null) return BadRequest(new { code = "VALIDATION", message = "oplId, lineId and startDate are required." });
        var v = b.Versions ?? (b.LineVersion is { } lv ? new() { [b.LineId.Value] = lv } : null);
        var o = await _plan.PlanOplAsync(b.OplId.Value, b.LineId.Value, b.StartDate.Value, b.Qty, v);
        return StatusCode(201, new { message = o.Message, lineVersions = o.LineVersions, warnings = o.Warnings });
    }

    [HttpPatch("strips/{id:guid}"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Move(Guid id, [FromBody] MoveBody b) => Out(await _plan.MoveStripAsync(id, b.LineId, b.StartDate, b.Qty, b.Versions));

    [HttpPost("strips/{id:guid}/split"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Split(Guid id, [FromBody] SplitBody b) => Out(await _plan.SplitAsync(id, b.FirstQty, b.TargetLineId, b.Versions));

    [HttpPost("strips/merge"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Merge([FromBody] MergeBody b) => Out(await _plan.MergeAsync(b.StripIds, b.Versions));

    [HttpPost("strips/{id:guid}/shift"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Shift(Guid id, [FromBody] ShiftBody b) => Out(await _plan.ShiftAsync(id, b.Direction == "back" ? -Math.Abs(b.Days) : Math.Abs(b.Days), b.Versions));

    [HttpPost("lines/{id:guid}/pull"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Pull(Guid id, [FromBody] VersionsBody b) => Out(await _plan.PullAsync(id, b.Versions));

    [HttpPost("strips/{id:guid}/jit"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Jit(Guid id, [FromBody] VersionsBody b) => Out(await _plan.JitAsync(id, b.Versions));

    [HttpPost("strips/{id:guid}/unload"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Unload(Guid id, [FromBody] UnloadBody b) => Out(await _plan.UnloadAsync(id, b.Qty, b.Versions));

    [HttpPost("strips/{id:guid}/learning-curve"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Lc(Guid id, [FromBody] LcBody b)
    {
        if (b.LearningCurveId != null && !await _db.LearningCurves.AnyAsync(c => c.Id == b.LearningCurveId)) return NotFound(new { code = "NOT_FOUND", message = "Learning curve not found." });
        return Out(await _plan.UpdateStripAsync(id, s => s.LearningCurveId = b.LearningCurveId, "Learning curve applied", b.LearningCurveId == null ? "removed" : "applied to strip", b.Versions));
    }

    [HttpPatch("strips/{id:guid}/note"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Note(Guid id, [FromBody] NoteBody b)
    {
        var note = string.IsNullOrWhiteSpace(b.Note) ? null : b.Note.Trim();
        if (note?.Length > 1000) return BadRequest(new { code = "VALIDATION", message = "Notes can be up to 1000 characters." });
        return Out(await _plan.UpdateStripAsync(id, s => s.Note = note, "Note added", note ?? "(cleared)", b.Versions));
    }

    private static string? CheckEff(decimal? v) => v is < 1 or > 150 ? "Efficiency must be between 1 and 150%." : null;

    [HttpPatch("strips/{id:guid}/efficiency"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> StripEff(Guid id, [FromBody] EffBody b)
    {
        if (CheckEff(b.Value) is { } err) return UnprocessableEntity(new { code = "RULE_BROKEN", message = err });
        if (b.Kind is not ("order" or "override")) return BadRequest(new { code = "VALIDATION", message = "kind must be 'order' or 'override'." });
        return Out(await _plan.UpdateStripAsync(id, s => { if (b.Kind == "order") s.EfficiencyOverride = b.Value; else s.OverridingFactor = b.Value; },
            b.Kind == "order" ? "Order efficiency (strip) edited" : "Over-riding factor set", b.Value is null ? "reset" : $"{b.Value}% from tomorrow", b.Versions));
    }

    [HttpPatch("opls/{id:guid}/efficiency"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> OplEff(Guid id, [FromBody] EffBody b)
    {
        if (CheckEff(b.Value) is { } err) return UnprocessableEntity(new { code = "RULE_BROKEN", message = err });
        if (b.Kind is not ("order" or "override")) return BadRequest(new { code = "VALIDATION", message = "kind must be 'order' or 'override'." });
        return Out(await _plan.UpdateOplAsync(id, o => { if (b.Kind == "order") o.EfficiencyOverride = b.Value; else o.OverridingFactor = b.Value; },
            b.Kind == "order" ? "Order efficiency edited" : "Over-riding factor (order) set", b.Value is null ? "reset" : $"{b.Value}% from tomorrow", b.Versions));
    }

    [HttpPut("lines/{lineId:guid}/product-efficiency/{productTypeId:guid}"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> LineEff(Guid lineId, Guid productTypeId, [FromBody] EffBody b)
    {
        await _plan.SetLineProductEfficiencyAsync(lineId, productTypeId, b.Value, b.Versions);
        return Ok(new { message = "Saved." });
    }

    [HttpPost("opls/{id:guid}/close"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Close(Guid id) => Ok(new { message = "OPL closed.", shortQty = await _plan.CloseOplAsync(id) });

    [HttpPut("lines/{id:guid}/calendar"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> PutCalendar(Guid id, [FromBody] CalendarBody b)
        => Out(await _plan.PutCalendarAsync(id, b.From, b.To, new PlanningService.CalendarEdit(b.Hours, b.Operators, b.QualityInspectors, b.Ironmen, b.Helpers, b.Note,
            b.IncludeNonWorking, b.IncludeHolidays, b.ResetHours, b.ResetOperators, b.ResetAll), b.Versions));

    [HttpPost("boards/recalibrate"), RequirePermission(Permissions.PlanningEdit)]
    public async Task<IActionResult> Recalibrate()
    {
        var (task, outcome) = await _plan.RecalibrateAsync();
        return Ok(new { jobId = task.Id, status = task.Status.ToString(), message = outcome?.Message ?? "Nothing to recalibrate.", result = task.ResultJson, lineVersions = outcome?.LineVersions });
    }
}
