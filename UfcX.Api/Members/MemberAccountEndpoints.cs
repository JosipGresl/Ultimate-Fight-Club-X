using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Members;

/// <summary>
/// An account that is linked to a member. HasAccess is false when the link is still there but no longer opens anything
/// (the child turned 18, the member left, or the account is deactivated).
/// </summary>
public record MemberAccountInfo(long UserId, string Email, string DisplayName, string AccessAs, bool HasAccess);

/// <summary>Who has access to a member's data, and taking it away. Admin only.</summary>
public static class MemberAccountEndpoints
{
    public static void MapMemberAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/members/{memberId:long}/accounts").RequireAuthorization("Admin");
        api.MapGet("", List);
        api.MapDelete("/{userId:long}", Remove);
    }

    private static async Task<IResult> List(long memberId, UfcxDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var clubId = user.GetClubId();
        if (!await db.Members.AnyAsync(m => m.Id == memberId && m.ClubId == clubId, ct)) return Results.NotFound();

        var active = await MemberLinks.Active(db, clubId).Where(l => l.MemberId == memberId).Select(l => l.UserId).ToListAsync(ct);
        var rows = await db.MemberUserLinks.AsNoTracking()
            .Where(l => l.ClubId == clubId && l.MemberId == memberId)
            .Join(db.AppUsers, l => l.UserId, u => u.Id, (l, u) => new { u.Id, u.Email, u.DisplayName, u.IsActive, l.AccessAs })
            .OrderBy(x => x.DisplayName).ToListAsync(ct);

        return Results.Ok(rows.Select(x =>
            new MemberAccountInfo(x.Id, x.Email, x.DisplayName, x.AccessAs, x.IsActive && active.Contains(x.Id))).ToList());
    }

    /// <summary>
    /// Takes the member away from the account at once. The account stays (a parent may have another child here), but a
    /// role that no longer stands for anybody goes too, so an account without any role cannot sign in.
    /// </summary>
    private static async Task<IResult> Remove(
        long memberId, long userId, UfcxDbContext db, ClaimsPrincipal user, HttpContext http, TimeProvider time, CancellationToken ct)
    {
        var clubId = user.GetClubId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        if (!await RemoveLinkAsync(db, clubId, memberId, userId, ct)) return Results.NotFound();

        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = clubId, UserId = user.GetUserId(), Action = "member.access_remove", EntityType = "member",
            EntityId = memberId, OccurredAt = time.GetUtcNow(), IpAddress = http.Connection.RemoteIpAddress
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Removes one link and, when it was the last one of its kind, the role. Run it inside a transaction.</summary>
    internal static async Task<bool> RemoveLinkAsync(UfcxDbContext db, long clubId, long memberId, long userId, CancellationToken ct)
    {
        var accessAs = await db.MemberUserLinks
            .Where(l => l.ClubId == clubId && l.MemberId == memberId && l.UserId == userId)
            .Select(l => l.AccessAs).FirstOrDefaultAsync(ct);
        if (accessAs is null) return false;

        // The link first: the database does not let go of a role while a link still rests on it.
        await db.MemberUserLinks
            .Where(l => l.ClubId == clubId && l.MemberId == memberId && l.UserId == userId).ExecuteDeleteAsync(ct);

        if (!await db.MemberUserLinks.AnyAsync(l => l.ClubId == clubId && l.UserId == userId && l.AccessAs == accessAs, ct))
            await db.ClubUserRoles.Where(r => r.ClubId == clubId && r.UserId == userId && r.Role == accessAs).ExecuteDeleteAsync(ct);
        return true;
    }
}
