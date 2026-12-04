using LineLoom.Data;
using Microsoft.AspNetCore.Mvc;

namespace LineLoom.Controllers;

/// <summary>Pages for the planning boards. All data comes from the JSON API (/api/v1/boards/...).</summary>
public class BoardController : AppController
{
    [HttpGet("/Board")]
    public IActionResult LineLevel() { ViewBag.CanEdit = Me.Has("*") || Me.Has(Permissions.PlanningEdit); return View(); }

    [HttpGet("/Board/High")]
    public IActionResult HighLevel() => View();
}
