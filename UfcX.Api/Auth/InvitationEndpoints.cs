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
}
