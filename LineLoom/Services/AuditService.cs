using System.Text.Json;
using LineLoom.Data;
using LineLoom.Domain;

namespace LineLoom.Services;

/// <summary>G-09: append-only audit trail for TnA, plans, allocations, orders and config.
/// Call before SaveChangesAsync so the audit row commits atomically with the change.</summary>
public class AuditService
{
    private readonly LineLoomDbContext _db;
    private readonly ICurrentUser _user;
    public AuditService(LineLoomDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public void Record(string entity, string? entityId, string action, string actionType, string? impact = null,
        OrderHeader? order = null, object? before = null, object? after = null)
        => _db.AuditLogs.Add(new AuditLog
        {
            TenantId = _user.TenantId, At = DateTime.UtcNow, UserId = _user.UserId, UserName = _user.UserName, Role = _user.Role,
            OrderId = order?.Id, OrderKey = order?.OrderKey, Entity = entity, EntityId = entityId, Action = action,
            ActionType = actionType, Impact = impact, Device = _user.Device,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = after is null ? null : JsonSerializer.Serialize(after),
        });
}
