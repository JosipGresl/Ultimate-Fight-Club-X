using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Email;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Auth;

/// <summary>Only names the log category (a static class cannot be used for that).</summary>
public sealed class InvitationMail;

public static class InvitationEndpoints
{
    public static readonly TimeSpan Validity = TimeSpan.FromDays(7);

    public static void MapInvitationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/invitations", Create).RequireAuthorization("Staff");
        app.MapGet("/api/invitations", List).RequireAuthorization("Staff");
        app.MapPost("/api/invitations/{id:long}/approve", Approve).RequireAuthorization("Admin");
        app.MapDelete("/api/invitations/{id:long}", Revoke).RequireAuthorization("Staff");
    }

    private static void Audit(UfcxDbContext db, HttpContext http, System.Security.Claims.ClaimsPrincipal actor,
        TimeProvider time, string action, long invitationId) =>
        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = actor.GetClubId(), UserId = actor.GetUserId(), Action = action,
            EntityType = "invitation", EntityId = invitationId, OccurredAt = time.GetUtcNow(),
            IpAddress = http.Connection.RemoteIpAddress   // never the e-mail or the code
        });

    /// <summary>Can this role be given for this member right now? Returns the answer to give when it cannot.</summary>
    private static async Task<IResult?> CheckMemberAsync(
        UfcxDbContext db, Member? member, string role, DateOnly today)
    {
        if (member is null || member.LeftOn is not null)
            return Results.NotFound();

        if (role == ClubRoles.Guardian && !(member.DateOfBirth is { } dob && AgeRules.IsMinor(dob, today)))
            return Results.Problem(title: "Skrbnik se može pozvati samo za maloljetnog člana.", statusCode: StatusCodes.Status400BadRequest);

        if (role == ClubRoles.Member && await db.MemberUserLinks.AnyAsync(l =>
                l.ClubId == member.ClubId && l.MemberId == member.Id && l.AccessAs == ClubRoles.Member))
            return Results.Problem(title: "Član već ima račun.", statusCode: StatusCodes.Status409Conflict);

        return null;
    }

    /// <summary>
    /// An admin's invitation can be used at once. A trainer's is only a request: an account made from it can open the
    /// member's medical scans, which the trainer must not see, so an admin has to look at the e-mail address first.
    /// The trainer never gets the code, otherwise they could use it themselves after the approval.
    /// </summary>
    private static async Task<IResult> Create(
        CreateInvitationRequest request, System.Security.Claims.ClaimsPrincipal principal,
        UfcxDbContext db, HttpContext http, TimeProvider time, IEmailSender email, ILogger<InvitationMail> log)
    {
        var clubId = principal.GetClubId();
        var userId = principal.GetUserId();
        var inviterRoles = principal.GetRoles();

        if (!ClubRoles.IsKnown(request.Role))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["role"] = ["Nepoznata uloga."] });

        if (!inviterRoles.Any(r => InvitePolicy.CanInvite(r, request.Role)))
            return Results.Forbid();

        if (!MailAddress.TryCreate(request.Email, out var address) || address.Address != request.Email.Trim() || address.Address.Length > 320)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Neispravna e-pošta."] });

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

        if (request.Role is ClubRoles.Member or ClubRoles.Guardian)
        {
            if (request.MemberId is not { } memberId)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["memberId"] = ["Član je obavezan za ovu ulogu."] });

            // Only a member the inviter may see: a trainer cannot invite (and so link an account to) a member outside their groups.
            var member = await MemberEndpoints.Visible(db, principal).AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == memberId);
            var problem = await CheckMemberAsync(db, member, request.Role, today);
            if (problem is not null) return problem;
        }

        var approved = inviterRoles.Contains(ClubRoles.Admin);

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
            ExpiresAt = now.Add(Validity),
            ApprovedAt = approved ? now : null,
            ApprovedByUserId = approved ? userId : null
        };

        await using var tx = await db.Database.BeginTransactionAsync();
        db.Invitations.Add(invitation);
        await db.SaveChangesAsync();   // the audit entry needs the id
        Audit(db, http, principal, time, approved ? "invitation.create" : "invitation.request", invitation.Id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        http.Response.Headers.CacheControl = "no-store";
        // For a request the token made above is thrown away: its hash only fills the required column.
        // Only an approved invitation has a code anyone may use.
        var sent = approved && await InvitationEmail.TrySendAsync(email, log, invitation.Email, token, invitation.ExpiresAt);
        return Results.Created($"/api/invitations/{invitation.Id}",
            new CreateInvitationResponse(invitation.Id, approved ? token : null, invitation.ExpiresAt, NeedsApproval: !approved, EmailSent: sent));
    }

    /// <summary>
    /// An admin approves what a trainer asked for. A new code is made now and shown only to the admin, who sends it
    /// to the person. The seven days start now, so a request that waited a while is still useful.
    /// </summary>
    private static async Task<IResult> Approve(
        long id, System.Security.Claims.ClaimsPrincipal principal, UfcxDbContext db, HttpContext http, TimeProvider time,
        IEmailSender email, ILogger<InvitationMail> log)
    {
        var clubId = principal.GetClubId();
        var userId = principal.GetUserId();

        var invitation = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.ClubId == clubId);
        if (invitation is null) return Results.NotFound();
        if (invitation.ApprovedAt is not null || invitation.AcceptedAt is not null)
            return Results.Problem(title: "Pozivnica je već odobrena.", statusCode: StatusCodes.Status409Conflict);

        // Things may have changed while it waited: the member left, turned 18 or already has an account.
        if (invitation.MemberId is { } memberId)
        {
            var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId && m.ClubId == clubId);
            var problem = await CheckMemberAsync(db, member, invitation.Role, today);
            if (problem is not null) return problem;
        }

        var (token, hash) = InvitationTokens.Generate();
        var now = time.GetUtcNow();
        var expires = now.Add(Validity);

        await using var tx = await db.Database.BeginTransactionAsync();
        // Atomic: of two admins who tap at the same moment only one gets a code.
        var changed = await db.Invitations
            .Where(i => i.Id == id && i.ClubId == clubId && i.ApprovedAt == null && i.AcceptedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.ApprovedAt, now)
                .SetProperty(i => i.ApprovedByUserId, userId)
                .SetProperty(i => i.TokenHash, hash)
                .SetProperty(i => i.ExpiresAt, expires));
        if (changed == 0)
            return Results.Problem(title: "Pozivnica je već odobrena.", statusCode: StatusCodes.Status409Conflict);

        Audit(db, http, principal, time, "invitation.approve", id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        http.Response.Headers.CacheControl = "no-store";
        var sent = await InvitationEmail.TrySendAsync(email, log, invitation.Email, token, expires);
        return Results.Ok(new CreateInvitationResponse(id, token, expires, EmailSent: sent));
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
        if (!includeClosed) query = query.Where(i => i.AcceptedAt == null && (i.ApprovedAt == null || i.ExpiresAt > now));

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
            i.ApprovedAt is null && i.AcceptedAt is null ? "awaiting_approval" : InvitationRules.Check(now, i.ExpiresAt, i.AcceptedAt) switch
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
        Audit(db, http, principal, time, "invitation.revoke", invitation.Id);
        await db.SaveChangesAsync();

        return Results.NoContent();
    }
}
