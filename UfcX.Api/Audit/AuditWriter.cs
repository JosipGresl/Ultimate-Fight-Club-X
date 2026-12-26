using System.Security.Claims;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;

namespace UfcX.Api.Audit;

/// <summary>
/// Adds one line to the audit log. It is saved together with the change itself (the caller calls SaveChanges), so there
/// is never a change without a line or a line without a change. No names, amounts or addresses: only who, what and when.
/// </summary>
public static class AuditWriter
{
    public static void Audit(this UfcxDbContext db, HttpContext http, ClaimsPrincipal actor, TimeProvider time,
        string action, string entityType, long? entityId) =>
        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = actor.GetClubId(), UserId = actor.GetUserId(), Action = action, EntityType = entityType,
            EntityId = entityId, OccurredAt = time.GetUtcNow(), IpAddress = http.Connection.RemoteIpAddress
        });
}
