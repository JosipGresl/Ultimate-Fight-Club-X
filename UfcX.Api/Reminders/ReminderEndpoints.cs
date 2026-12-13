using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Core.Auth;

namespace UfcX.Api.Reminders;

public static class ReminderEndpoints
{
    public static void MapReminderEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapPost("/reminders/run", Run);
        api.MapGet("/notifications", ListNotifications);
        api.MapPost("/notifications/{id:long}/read", MarkRead);
    }

    /// <summary>Starts the reminders for this club now (the worker does the same every hour). Admin only.</summary>
    private static async Task<IResult> Run(ReminderService reminders, ClaimsPrincipal user, CancellationToken ct) =>
        user.GetRoles().Contains(ClubRoles.Admin)
            ? Results.Ok(await reminders.RunAsync(user.GetClubId(), ct))
            : Results.Forbid();

    /// <summary>Only the person's own notifications, newest first.</summary>
    private static async Task<IResult> ListNotifications(
        UfcxDbContext db, ClaimsPrincipal user, bool unreadOnly = false, int limit = 50)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();
        limit = Math.Clamp(limit, 1, 200);

        var query = db.Notifications.AsNoTracking().Where(n => n.ClubId == clubId && n.RecipientUserId == userId);
        if (unreadOnly) query = query.Where(n => n.ReadAt == null);

        var items = await query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(limit)
            .Select(n => new NotificationInfo(n.Id, n.Type, n.Title, n.Body, n.RelatedDate, n.MemberId, n.CreatedAt, n.ReadAt))
            .ToListAsync();
        return Results.Ok(items);
    }

    private static async Task<IResult> MarkRead(long id, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();
        var notification = await db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.ClubId == clubId && n.RecipientUserId == userId);
        if (notification is null) return Results.NotFound();   // someone else's notice looks like no notice

        notification.ReadAt ??= time.GetUtcNow();
        await db.SaveChangesAsync();
        return Results.NoContent();
    }
}
