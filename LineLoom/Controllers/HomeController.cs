using System.Diagnostics;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

public class HomeController : AppController
{
    private readonly LineLoomDbContext _db;
    public HomeController(LineLoomDbContext db) => _db = db;

    public IActionResult Index() => RedirectToAction("Planner", "Dashboards");

    [AllowAnonymous, ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}
