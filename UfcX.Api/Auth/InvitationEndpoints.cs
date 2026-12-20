using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Auth;

public static class InvitationEndpoints
{
    public static readonly TimeSpan Validity = TimeSpan.FromDays(7);

    public static void MapInvitationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/invitations", Create).RequireAuthorization("Staff");
        app.MapGet("/api/invitations", List).RequireAuthorization("Staff");
        app.MapDelete("/api/invitations/{id:long}", Revoke).RequireAuthorization("Staff");
    }

    private static async Task<IResult> Create(
        CreateInvitationRequest request, System.Security.Claims.ClaimsPrincipal principal,
        UfcxDbContext db, TimeProvider time)
    {
        var clubId = principal.GetClubId();
        var userId = principal.GetUserId();
        var inviterRoles = principal.GetRoles();

        if (!ClubRoles.IsKnown(request.Role))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["Nepoznata uloga."] });

        if (!inviterRoles.Any(r => InvitePolicy.CanInvite(r, request.Role)))
            return Results.Forbid();

        if (!MailAddress.TryCreate(request.Email, out var address) || address.Address != request.Email.Trim())
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Neispravna e-pošta."] });

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

        if (request.Role is ClubRoles.Member or ClubRoles.Guardian)
        {
            if (request.MemberId is not { } memberId)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["memberId"] = ["Član je obavezan za ovu ulogu."] });

            // Only a member the inviter may see: a trainer cannot invite (and so link an account to) a member outside their groups.
            var member = await MemberEndpoints.Visible(db, principal).AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == memberId);
            if (member is null || member.LeftOn is not null)
                return Results.NotFound();

            if (request.Role == ClubRoles.Guardian && !(member.DateOfBirth is { } dob && AgeRules.IsMinor(dob, today)))
                return Results.Problem(title: "Skrbnik se može pozvati samo za maloljetnog člana.", statusCode: StatusCodes.Status400BadRequest);

            if (request.Role == ClubRoles.Member &&
                await db.MemberUserLinks.AnyAsync(l => l.ClubId == clubId && l.MemberId == memberId && l.AccessAs == ClubRoles.Member))
                return Results.Problem(title: "Član već ima račun.", statusCode: StatusCodes.Status409Conflict);
        }

        var (token, hash) = InvitationTokens.Generate();
        var now = time.GetUtcNow();
        var invitation = new Invitation
        {
            ClubId = clubId,
            Email = request.Email.Trim(),
            Role = request.Role,
            MemberId = request.MemberId,
            TokenHash = hash,
            InvitedByUserId = userId,
            CreatedAt = now,
            ExpiresAt = now.Add(Validity)
        };
        db.Invitations.Add(invitation);
        await db.SaveChangesAsync();

        return Results.Created($"/api/invitations/{invitation.Id}",
            new CreateInvitationResponse(invitation.Id, token, invitation.ExpiresAt));
    }

    /// <summary>
    /// The invitations still waiting to be used (all of them with includeClosed). An admin sees the whole club's,
    /// a trainer only their own. The code itself is not stored and so cannot be listed.
    /// </summary>
    private static async Task<IResult> List(
        System.Security.Claims.ClaimsPrincipal principal, UfcxDbContext db, TimeProvider time, bool includeClosed = false)
    {
        var clubId = principal.GetClubId();
        var userId = principal.GetUserId();
        var isAdmin = principal.GetRoles().Contains(ClubRoles.Admin);
        var now = time.GetUtcNow();

        var query = db.Invitations.AsNoTracking().Where(i => i.ClubId == clubId);
        if (!isAdmin) query = query.Where(i => i.InvitedByUserId == userId);
        if (!includeClosed) query = query.Where(i => i.AcceptedAt == null && i.ExpiresAt > now);

        var invitations = await query.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).Take(200).ToListAsync();

        var memberIds = invitations.Where(i => i.MemberId != null).Select(i => i.MemberId!.Value).Distinct().ToList();
        var memberNames = await db.Members.AsNoTracking().Where(m => m.ClubId == clubId && memberIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.FullName);

        var inviterIds = invitations.Select(i => i.InvitedByUserId).Distinct().ToList();
        var inviterNames = await db.AppUsers.AsNoTracking().Where(u => inviterIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName);

        var items = invitations.Select(i => new InvitationInfo(
            i.Id, i.Email, i.Role, i.MemberId,
            i.MemberId is { } memberId && memberNames.TryGetValue(memberId, out var memberName) ? memberName : null,
            inviterNames.TryGetValue(i.InvitedByUserId, out var inviter) ? inviter : null,
            i.CreatedAt, i.ExpiresAt, i.AcceptedAt,
            InvitationRules.Check(now, i.ExpiresAt, i.AcceptedAt) switch
            {
                InvitationState.Usable => "pending",
                InvitationState.Used => "accepted",
                _ => "expired"
            })).ToList();

        return Results.Ok(items);
    }

    /// <summary>Takes back an invitation that has not been used (also an expired one). An admin any, a trainer their own.</summary>
    private static async Task<IResult> Revoke(
        long id, System.Security.Claims.ClaimsPrincipal principal, UfcxDbContext db, HttpContext http, TimeProvider time)
    {
        var clubId = principal.GetClubId();
        var userId = principal.GetUserId();
        var isAdmin = principal.GetRoles().Contains(ClubRoles.Admin);

        var invitation = await db.Invitations.FirstOrDefaultAsync(i =>
            i.Id == id && i.ClubId == clubId && (isAdmin || i.InvitedByUserId == userId));
        if (invitation is null) return Results.NotFound();
        if (invitation.AcceptedAt is not null)
            return Results.Problem(title: "Pozivnica je već iskorištena.", statusCode: StatusCodes.Status409Conflict);

        db.Invitations.Remove(invitation);
        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = clubId, UserId = userId, Action = "invitation.revoke",
            EntityType = "invitation", EntityId = invitation.Id, OccurredAt = time.GetUtcNow(),
            IpAddress = http.Connection.RemoteIpAddress
        });
        await db.SaveChangesAsync();

        return Results.NoContent();
    }
}
