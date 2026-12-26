using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Auth;

public static class AuthEndpoints
{
    // Hash of a random password, verified when the e-mail does not exist, so that the
    // response time does not reveal which e-mails have an account.
    private static readonly string DummyHash = new PasswordHasher<AppUser>()
        .HashPassword(new AppUser(), Guid.NewGuid().ToString("N"));

    private const int MaxDisplayNameLength = 200;   // the size of the column

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").RequireRateLimiting("auth");
        auth.MapPost("/login", Login);
        auth.MapPost("/accept-invitation", AcceptInvitation);

        // Every phone does this about twice an hour and a whole club can share one Wi-Fi address, so it has its own,
        // wider limit. Guessing is hopeless anyway: the token has 256 random bits.
        app.MapPost("/api/auth/refresh", Refresh).RequireRateLimiting("refresh");
        app.MapPost("/api/auth/logout", Logout).RequireRateLimiting("refresh");

        app.MapGet("/api/me", Me).RequireAuthorization();
    }

    /// <summary>A stored value that is not a real hash (a placeholder, a bad import) is a failed login, not a server error.</summary>
    private static PasswordVerificationResult Verify(IPasswordHasher<AppUser> hasher, AppUser user, string password)
    {
        try { return hasher.VerifyHashedPassword(user, user.PasswordHash, password); }
        catch (FormatException) { return PasswordVerificationResult.Failed; }
    }

    private static IResult InvalidLogin() =>
        Results.Problem(title: "Neispravna e-pošta ili lozinka.", statusCode: StatusCodes.Status401Unauthorized);

    private static IResult TooManyAttempts(HttpContext http, TimeSpan wait)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString();
        return Results.Problem(title: $"Previše neuspjelih prijava. Pokušaj ponovno za {minutes} min.",
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    private static async Task<IResult> Login(
        LoginRequest request, UfcxDbContext db, IPasswordHasher<AppUser> hasher, SessionService sessions, LoginThrottle throttle,
        HttpContext http, TimeProvider time)
    {
        var email = (request.Email ?? "").Trim().ToLower();
        var address = http.Connection.RemoteIpAddress;

        // Checked before the password and also for accounts that do not exist, so the answer reveals neither.
        if (throttle.MustWait(email, address) is { } wait) return TooManyAttempts(http, wait);

        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email.ToLower() == email);

        if (user is null)
        {
            hasher.VerifyHashedPassword(new AppUser(), DummyHash, request.Password ?? "");
            throttle.Failed(email, address);
            return InvalidLogin();
        }

        var verdict = Verify(hasher, user, request.Password ?? "");
        if (verdict == PasswordVerificationResult.Failed || !user.IsActive)
        {
            throttle.Failed(email, address);
            await RecordFailedLoginAsync(db, user.Id, http, time);
            return InvalidLogin();
        }
        throttle.Succeeded(email, address);

        var roles = await db.ClubUserRoles.Where(r => r.UserId == user.Id)
            .Select(r => new { r.ClubId, r.Role }).ToListAsync();

        var (outcome, clubId) = ClubSelection.Choose(roles.Select(r => r.ClubId).Distinct().ToList(), request.ClubId);
        switch (outcome)
        {
            case ClubSelectionOutcome.NoClub:
                return Results.Problem(title: "Račun nije povezan ni s jednim klubom.", statusCode: StatusCodes.Status403Forbidden);
            case ClubSelectionOutcome.MustChoose:
                return Results.Problem(title: "Račun pripada većem broju klubova; navedi clubId.", statusCode: StatusCodes.Status400BadRequest);
            case ClubSelectionOutcome.NotAllowed:
                return InvalidLogin();
        }

        var clubRoles = roles.Where(r => r.ClubId == clubId).Select(r => r.Role).ToList();
        user.LastLoginAt = time.GetUtcNow();   // saved together with the new sign-in

        return Results.Ok(await sessions.IssueAsync(user, clubId!.Value, clubRoles));
    }

    /// <summary>
    /// A wrong password for a real account goes into the log of its club, so an admin sees that someone is trying. The
    /// throttle keeps an attacker from filling the log. An address without an account is not written down anywhere.
    /// </summary>
    private static async Task RecordFailedLoginAsync(UfcxDbContext db, long userId, HttpContext http, TimeProvider time)
    {
        var clubIds = await db.ClubUserRoles.AsNoTracking().Where(r => r.UserId == userId).Select(r => r.ClubId).Distinct().ToListAsync();
        foreach (var clubId in clubIds)
            db.AuditLog.Add(new AuditLogEntry
            {
                ClubId = clubId, UserId = null, Action = "user.login_failed",   // nobody proved who they are
                EntityType = "user", EntityId = userId, OccurredAt = time.GetUtcNow(), IpAddress = http.Connection.RemoteIpAddress
            });
        await db.SaveChangesAsync();
    }

    private static async Task<IResult> Refresh(RefreshRequest request, SessionService sessions, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await sessions.RenewAsync(request.RefreshToken, ct) is { } next ? Results.Ok(next) : Results.Unauthorized();
    }

    /// <summary>Always the same answer, also for a token that does not exist.</summary>
    private static async Task<IResult> Logout(RefreshRequest request, SessionService sessions, CancellationToken ct)
    {
        await sessions.EndAsync(request.RefreshToken, ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Uses an invitation code. For a new address it makes the account. When the address already has an account (a
    /// parent with a second child in the club, a trainer who is also a member), the person proves it is theirs with the
    /// password they already have, and the account gets the new member or role. The code alone is never enough for that.
    /// </summary>
    private static async Task<IResult> AcceptInvitation(
        AcceptInvitationRequest request, UfcxDbContext db, IPasswordHasher<AppUser> hasher, LoginThrottle throttle,
        HttpContext http, TimeProvider time)
    {
        // The same answer for "no such token", "used" and "expired": nothing to learn by guessing.
        IResult Refused() => Results.Problem(title: "Pozivnica nije valjana ili je istekla.", statusCode: StatusCodes.Status400BadRequest);
        IResult Conflict(string title) => Results.Problem(title: title, statusCode: StatusCodes.Status409Conflict);

        var hash = InvitationTokens.Hash(request.Token ?? "");
        var invitation = await db.Invitations.AsNoTracking().FirstOrDefaultAsync(i => i.TokenHash == hash);
        // Not approved: no code was ever given out for it, so this cannot normally happen. The lock stays anyway.
        if (invitation is null || invitation.ApprovedAt is null) return Refused();

        var now = time.GetUtcNow();
        if (InvitationRules.Check(now, invitation.ExpiresAt, invitation.AcceptedAt) != InvitationState.Usable)
            return Refused();

        var email = invitation.Email.Trim().ToLower();
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Email.ToLower() == email);
        var isNew = user is null;

        if (user is not null)
        {
            var address = http.Connection.RemoteIpAddress;
            if (throttle.MustWait(email, address) is { } wait) return TooManyAttempts(http, wait);
            if (!user.IsActive) return Refused();
            if (Verify(hasher, user, request.Password ?? "") == PasswordVerificationResult.Failed)
            {
                throttle.Failed(email, address);
                return Results.ValidationProblem(new Dictionary<string, string[]>
                    { ["password"] = ["Račun s ovom e-poštom već postoji. Upiši lozinku tog računa."] });
            }
            throttle.Succeeded(email, address);

            // The app signs in to one club; a second one would lock the person out of both.
            if (await db.ClubUserRoles.AnyAsync(r => r.UserId == user.Id && r.ClubId != invitation.ClubId))
                return Conflict("Račun pripada drugom klubu. Zatraži pozivnicu na drugu e-poštu.");
        }
        else
        {
            var errors = new Dictionary<string, string[]>();
            if (PasswordRules.Validate(request.Password, email) is { } passwordError) errors["password"] = [passwordError];
            if (string.IsNullOrWhiteSpace(request.DisplayName)) errors["displayName"] = ["Ime je obavezno."];
            else if (request.DisplayName.Trim().Length > MaxDisplayNameLength) errors["displayName"] = [$"Ime smije imati najviše {MaxDisplayNameLength} znakova."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            user = new AppUser { Email = invitation.Email.Trim(), DisplayName = request.DisplayName!.Trim(), IsActive = true };
            user.PasswordHash = hasher.HashPassword(user, request.Password!);
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        if (isNew) db.AppUsers.Add(user);

        try
        {
            await db.SaveChangesAsync();

            // Atomic claim: only one concurrent request can flip AcceptedAt from null. The database
            // requires accepted_at and accepted_user_id to be set together, so both are set at once.
            var claimed = await db.Invitations
                .Where(i => i.Id == invitation.Id && i.TokenHash == hash && i.ApprovedAt != null && i.AcceptedAt == null && i.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.AcceptedAt, now)
                    .SetProperty(i => i.AcceptedUserId, user.Id));
            if (claimed == 0) return Refused();   // the transaction is rolled back when it is disposed

            if (isNew || !await db.ClubUserRoles.AnyAsync(r =>
                    r.ClubId == invitation.ClubId && r.UserId == user.Id && r.Role == invitation.Role))
            {
                db.ClubUserRoles.Add(new ClubUserRole { ClubId = invitation.ClubId, UserId = user.Id, Role = invitation.Role });
                await db.SaveChangesAsync();   // the role first: the database checks that the link rests on it
            }
            if (invitation.MemberId is { } memberId)
                db.MemberUserLinks.Add(new MemberUserLink
                {
                    ClubId = invitation.ClubId, MemberId = memberId, UserId = user.Id, AccessAs = invitation.Role
                });
            db.AuditLog.Add(new AuditLogEntry
            {
                ClubId = invitation.ClubId, UserId = user.Id, Action = "invitation.accept", EntityType = "invitation",
                EntityId = invitation.Id, OccurredAt = now, IpAddress = http.Connection.RemoteIpAddress
            });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(isNew ? "Račun s ovom e-poštom već postoji. Pokušaj ponovno." : "Ovaj račun je već povezan s članom.");
        }

        return Results.Created($"/api/me", new AcceptInvitationResponse(user.Id, user.Email));
    }

    private static async Task<IResult> Me(System.Security.Claims.ClaimsPrincipal principal, UfcxDbContext db)
    {
        var userId = principal.GetUserId();
        var clubId = principal.GetClubId();

        var user = await db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive);
        if (user is null) return Results.Unauthorized();

        // Roles are read from the database, not trusted from the token: a revoked role works at once.
        var roles = await db.ClubUserRoles.Where(r => r.UserId == userId && r.ClubId == clubId)
            .Select(r => r.Role).ToListAsync();
        if (roles.Count == 0) return Results.Forbid();

        var members = await MemberLinks.Active(db, clubId)
            .Where(l => l.UserId == userId)
            .Join(db.Members, l => new { l.ClubId, l.MemberId }, m => new { m.ClubId, MemberId = m.Id },
                (l, m) => new LinkedMember(m.Id, m.FullName, l.AccessAs))
            .ToListAsync();

        return Results.Ok(new MeResponse(user.Id, user.Email, user.DisplayName, clubId, roles, members));
    }
}
