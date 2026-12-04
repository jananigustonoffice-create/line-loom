using System.Security.Claims;

namespace LineLoom.Services;

public interface ICurrentUser
{
    Guid TenantId { get; }
    Guid? UserId { get; }
    string? UserName { get; }
    string? Role { get; }
    bool IsAuthenticated { get; }
    bool Has(string permission);
    string? Device { get; }
    Guid[] FactoryIds { get; }
    Guid[] BuyerIds { get; }
}

public class CurrentUser : ICurrentUser
{
    /// <summary>Tenant used before sign-in (login page, seeding). Replaced by the user's tenant claim after sign-in.</summary>
    public static Guid DefaultTenantId { get; set; }

    private readonly IHttpContextAccessor _http;
    public CurrentUser(IHttpContextAccessor http) => _http = http;
    private ClaimsPrincipal? P => _http.HttpContext?.User;

    public bool IsAuthenticated => P?.Identity?.IsAuthenticated == true;
    public Guid TenantId => Guid.TryParse(P?.FindFirstValue("tenant_id"), out var t) ? t : DefaultTenantId;
    public Guid? UserId => Guid.TryParse(P?.FindFirstValue(ClaimTypes.NameIdentifier), out var u) ? u : null;
    public string? UserName => P?.Identity?.Name;
    public string? Role => P?.FindFirstValue(ClaimTypes.Role);
    public Guid[] FactoryIds => P?.FindAll("factory").Select(c => Guid.Parse(c.Value)).ToArray() ?? Array.Empty<Guid>();
    public Guid[] BuyerIds => P?.FindAll("buyer").Select(c => Guid.Parse(c.Value)).ToArray() ?? Array.Empty<Guid>();
    public bool Has(string permission) => P?.HasClaim("perm", permission) == true || P?.HasClaim("perm", "*") == true;
    public string? Device => _http.HttpContext?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua[..Math.Min(ua.Length, 300)] : null;
}
