using LineLoom.Data;
using LineLoom.Infrastructure;
using LineLoom.Services;
using Microsoft.AspNetCore.Mvc;

namespace LineLoom.Controllers;

/// <summary>Status of the Excel sync of the production plans, with a button to check now.</summary>
[Route("PlanSync")]
[RequirePermission(Permissions.ConfigEdit)]
public class PlanSyncController : AppController
{
    private readonly PlanSyncState _state;
    private readonly PlanSyncHostedService _service;
    private readonly IConfiguration _cfg;
    public PlanSyncController(PlanSyncState state, PlanSyncHostedService service, IConfiguration cfg) { _state = state; _service = service; _cfg = cfg; }

    [HttpGet("")]
    public IActionResult Index()
    {
        ViewBag.Path = _cfg["PlanSync:Path"];
        ViewBag.Enabled = _cfg.GetValue("PlanSync:Enabled", false);
        ViewBag.Apply = _cfg.GetValue("PlanSync:Apply", false);
        ViewBag.Minutes = _cfg.GetValue("PlanSync:Minutes", 1);
        return View(_state);
    }

    /// <summary>apply=false lists what would change without saving.</summary>
    [HttpPost("Run")]
    public async Task<IActionResult> Run(bool apply)
    {
        var r = await _service.RunAsync(apply, true, HttpContext.RequestAborted);
        if (r == null) this.Success("A check is already running. Try again in a moment."); else _state.Last = r;
        return RedirectToAction(nameof(Index));
    }
}
