using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Data;

namespace UfcX.Api.Audit;

/// <summary>One line of the audit log. Who did what to what, and when. No details and no IP address.</summary>
public record AuditEntryInfo(long Id, DateTimeOffset OccurredAt, long? UserId, string? UserName,
    string Action, string EntityType, long? EntityId);

/// <summary>The audit log of the club, for the admin. Newest first, read in pages.</summary>
public static class AuditEndpoints
{
    public const int MaxLimit = 100;

    public static void MapAuditEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/audit-log", List).RequireAuthorization("Admin");

    /// <summary>
    /// limit: 1 to 100 (default 50). beforeId: give the smallest Id of the previous page to get the next one.
    /// action and entityType narrow the list to one kind of event.
    /// </summary>
    private static async Task<IResult> List(
        UfcxDbContext db, ClaimsPrincipal user, int limit = 50, long? beforeId = null,
        string? action = null, string? entityType = null)
    {
        var clubId = user.GetClubId();
        limit = Math.Clamp(limit, 1, MaxLimit);

        var query = db.AuditLog.AsNoTracking().Where(a => a.ClubId == clubId);
        if (beforeId is { } before) query = query.Where(a => a.Id < before);
        if (!string.IsNullOrWhiteSpace(action)) { var wantedAction = action.Trim(); query = query.Where(x => x.Action == wantedAction); }
        if (!string.IsNullOrWhiteSpace(entityType)) { var wantedType = entityType.Trim(); query = query.Where(x => x.EntityType == wantedType); }

        var rows = await query.OrderByDescending(a => a.Id).Take(limit).ToListAsync();

        var userIds = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName);

        var items = rows.Select(r => new AuditEntryInfo(
            r.Id, r.OccurredAt, r.UserId,
            r.UserId is { } id && names.TryGetValue(id, out var name) ? name : null,
            r.Action, r.EntityType, r.EntityId)).ToList();

        return Results.Ok(items);
    }
}
