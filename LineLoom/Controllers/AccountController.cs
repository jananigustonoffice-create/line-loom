using System.Security.Claims;
using System.Text.Json;
using LineLoom.Data;
using LineLoom.Domain;
using LineLoom.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LineLoom.Controllers;

[AllowAnonymous]
public class AccountController : Controller
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);
    private readonly LineLoomDbContext _db;
    public AccountController(LineLoomDbContext db) => _db = db;

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        // already signed in: go to the app, not back to the sign-in screen
        if (User.Identity?.IsAuthenticated == true) return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction("Index", "Home");
        ViewBag.ReturnUrl = returnUrl; return View();
    }

    [HttpPost]
    public async Task<IActionResult> Login(string username, string password, string? returnUrl = null)
    {
        const string generic = "Invalid username or password.";   // never reveals which field was wrong (US-001)
        var user = await _db.Users.Include(u => u.Role).Include(u => u.Factories).Include(u => u.Buyers)
            .FirstOrDefaultAsync(u => u.Username == username);

        if (user is null) { ModelState.AddModelError("", generic); return View(); }
        if (user.LockedUntil is { } until && until > DateTime.UtcNow)
        { ModelState.AddModelError("", $"Account locked after too many failed attempts. Try again in {Math.Ceiling((until - DateTime.UtcNow).TotalMinutes)} minute(s)."); return View(); }

        var hasher = new PasswordHasher<AppUser>();
        var ok = hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? "") != PasswordVerificationResult.Failed;
        if (!ok)
        {
            user.FailedLogins++;
            if (user.FailedLogins >= MaxFailures) { user.LockedUntil = DateTime.UtcNow + LockFor; user.FailedLogins = 0; }
            await _db.SaveChangesAsync();
            ModelState.AddModelError("", generic); return View();
        }
        if (user.Status != UserStatus.Active || user.Role is null)
        { ModelState.AddModelError("", generic); return View(); }   // archived / not yet activated users cannot sign in (US-021)

        user.FailedLogins = 0; user.LockedUntil = null;
        _db.AuditLogs.Add(new AuditLog { TenantId = user.TenantId, At = DateTime.UtcNow, UserId = user.Id, UserName = user.Username, Role = user.Role.Name,
            Entity = "Session", Action = "Signed in", ActionType = "LOGIN", Device = Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua[..Math.Min(300, ua.Length)] : null });
        await _db.SaveChangesAsync();

        var perms = JsonSerializer.Deserialize<string[]>(user.Role.PermissionsJson) ?? Array.Empty<string>();
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.Username), new(ClaimTypes.Role, user.Role.Name),
            new("tenant_id", user.TenantId.ToString()), new("display_name", user.Name),
        };
        if (user.TeamId != null) claims.Add(new Claim("team", user.TeamId.Value.ToString()));
        claims.AddRange(perms.Select(p => new Claim("perm", p)));
        claims.AddRange(user.Factories.Select(f => new Claim("factory", f.FactoryId.ToString())));
        claims.AddRange(user.Buyers.Select(b => new Claim("buyer", b.BuyerId.ToString())));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction("Index", "Home");
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Logout() { await HttpContext.SignOutAsync(); return RedirectToAction(nameof(Login)); }

    [HttpGet] public IActionResult AccessDenied() => View();
}
