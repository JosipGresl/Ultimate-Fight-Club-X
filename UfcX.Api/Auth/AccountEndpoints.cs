using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Auth;

/// <summary>Passwords and accounts: changing your own password, and an admin looking after the club's accounts.</summary>
public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        // The same limit per address as sign-in: a stolen token must not be able to guess the current password.
        app.MapPost("/api/me/password", ChangePassword).RequireAuthorization().RequireRateLimiting("auth");

        var users = app.MapGroup("/api/users").RequireAuthorization("Admin");
        users.MapGet("/", List);
        users.MapPost("/{id:long}/reset-password", ResetPassword);
        users.MapPost("/{id:long}/deactivate", Deactivate);
        users.MapPost("/{id:long}/activate", Activate);
    }

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult Conflict(string title) => Results.Problem(title: title, statusCode: StatusCodes.Status409Conflict);

    private static void Audit(UfcxDbContext db, HttpContext http, ClaimsPrincipal actor, TimeProvider time, string action, long userId) =>
        db.AuditLog.Add(new AuditLogEntry
        {
            ClubId = actor.GetClubId(), UserId = actor.GetUserId(), Action = action,
            EntityType = "user", EntityId = userId, OccurredAt = time.GetUtcNow(),
            IpAddress = http.Connection.RemoteIpAddress   // never the password, not even in the details
        });

    private static bool PasswordMatches(IPasswordHasher<AppUser> hasher, AppUser user, string password)
    {
        try { return hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed; }
        catch (FormatException) { return false; }   // a stored value that is not a real hash is a wrong password
    }

    // ----- your own password ------------------------------------------------------------------

    private static async Task<IResult> ChangePassword(
        ChangePasswordRequest request, ClaimsPrincipal principal, UfcxDbContext db,
        IPasswordHasher<AppUser> hasher, SessionService sessions, HttpContext http, TimeProvider time)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrEmpty(request.CurrentPassword)) errors["currentPassword"] = ["Upiši trenutnu lozinku."];
        var problem = PasswordRules.Validate(request.NewPassword);
        if (problem is not null) errors["newPassword"] = [problem];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var userId = principal.GetUserId();
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == userId && u.IsActive);
        if (user is null) return Results.Unauthorized();

        // Checked again with the address, which is only known now.
        if (PasswordRules.Validate(request.NewPassword, user.Email) is { } weak) return Invalid("newPassword", weak);

        // A wrong current password is a 400, not a 401: a 401 would make the app think the sign-in ran out.
        if (!PasswordMatches(hasher, user, request.CurrentPassword!))
            return Invalid("currentPassword", "Trenutna lozinka nije točna.");
        if (request.NewPassword == request.CurrentPassword)
            return Invalid("newPassword", "Nova lozinka mora biti drugačija od trenutne.");

        user.PasswordHash = hasher.HashPassword(user, request.NewPassword!);
        user.MustChangePassword = false;
        Audit(db, http, principal, time, "user.password_change", user.Id);

        // Whoever else was signed in with the old password is out. This phone gets new tokens, so the person who just
        // changed the password does not have to sign in again.
        await using var tx = await db.Database.BeginTransactionAsync();
        await sessions.EndAllAsync(user);
        var next = await sessions.IssueAsync(user, principal.GetClubId(), principal.GetRoles());
        await tx.CommitAsync();

        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(next);
    }

    // ----- the club's accounts (admin) ------------------------------------------------------------

    private static async Task<IResult> List(UfcxDbContext db, ClaimsPrincipal principal)
    {
        var clubId = principal.GetClubId();
        var selfId = principal.GetUserId();

        var roles = await db.ClubUserRoles.AsNoTracking().Where(r => r.ClubId == clubId)
            .Select(r => new { r.UserId, r.Role }).ToListAsync();
        var ids = roles.Select(r => r.UserId).Distinct().ToList();

        var users = await db.AppUsers.AsNoTracking().Where(u => ids.Contains(u.Id))
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Email).ToListAsync();

        var inOtherClubs = (await db.ClubUserRoles.AsNoTracking()
                .Where(r => r.ClubId != clubId && ids.Contains(r.UserId))
                .Select(r => r.UserId).Distinct().ToListAsync()).ToHashSet();

        var links = await db.MemberUserLinks.AsNoTracking()
            .Where(l => l.ClubId == clubId && ids.Contains(l.UserId))
            .Join(db.Members, l => new { l.ClubId, l.MemberId }, m => new { m.ClubId, MemberId = m.Id },
                (l, m) => new { l.UserId, m.FullName })
            .ToListAsync();

        var rolesByUser = roles.GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => g.Select(r => r.Role).OrderBy(r => r).ToList());
        var membersByUser = links.GroupBy(l => l.UserId).ToDictionary(g => g.Key, g => g.Select(l => l.FullName).OrderBy(n => n).ToList());

        var items = users.Select(u =>
        {
            var userRoles = rolesByUser[u.Id];
            return new AccountInfo(
                u.Id, u.Email, u.DisplayName, userRoles,
                membersByUser.TryGetValue(u.Id, out var names) ? names : [],
                u.IsActive, IsSelf: u.Id == selfId,
                CanManage: u.Id != selfId && !userRoles.Contains(ClubRoles.Admin) && !inOtherClubs.Contains(u.Id));
        }).ToList();

        return Results.Ok(items);
    }

    /// <summary>
    /// The account an admin may change, or the answer to give instead. Not your own account (use "change password"),
    /// not another admin (that would be a takeover), and not an account that also belongs to another club.
    /// </summary>
    private static async Task<(AppUser? User, IResult? Problem)> FindManageableAsync(
        long id, UfcxDbContext db, ClaimsPrincipal principal)
    {
        var clubId = principal.GetClubId();
        var roles = await db.ClubUserRoles.Where(r => r.UserId == id && r.ClubId == clubId).Select(r => r.Role).ToListAsync();
        if (roles.Count == 0) return (null, Results.NotFound());

        if (id == principal.GetUserId())
            return (null, Conflict("Svoju lozinku mijenjaš u izborniku Promijeni lozinku, a vlastiti račun ne možeš deaktivirati."));
        if (roles.Contains(ClubRoles.Admin))
            return (null, Conflict("Računi administratora se ne mijenjaju ovdje."));
        if (await db.ClubUserRoles.AnyAsync(r => r.UserId == id && r.ClubId != clubId))
            return (null, Conflict("Račun pripada i drugom klubu pa ga ovdje ne možeš mijenjati."));

        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == id);
        return user is null ? (null, Results.NotFound()) : (user, null);
    }

    /// <summary>
    /// For someone who lost their password: a new random one, shown once to the admin, who gives it to them in person.
    /// The person then changes it themselves. (There is no e-mail sending, so there is no reset link.)
    /// </summary>
    private static async Task<IResult> ResetPassword(
        long id, UfcxDbContext db, ClaimsPrincipal principal, IPasswordHasher<AppUser> hasher, SessionService sessions,
        HttpContext http, TimeProvider time)
    {
        var (user, problem) = await FindManageableAsync(id, db, principal);
        if (problem is not null) return problem;

        var temporary = TemporaryPasswords.Generate();
        user!.PasswordHash = hasher.HashPassword(user, temporary);
        user.MustChangePassword = true;   // the admin has seen this one
        Audit(db, http, principal, time, "user.password_reset", user.Id);
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await sessions.EndAllAsync(user);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }

        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new PasswordResetResponse(temporary));
    }

    private static Task<IResult> Deactivate(
        long id, UfcxDbContext db, ClaimsPrincipal principal, SessionService sessions, HttpContext http, TimeProvider time) =>
        SetActiveAsync(id, false, "user.deactivate", db, principal, sessions, http, time);

    private static Task<IResult> Activate(
        long id, UfcxDbContext db, ClaimsPrincipal principal, SessionService sessions, HttpContext http, TimeProvider time) =>
        SetActiveAsync(id, true, "user.activate", db, principal, sessions, http, time);

    /// <summary>Doing it twice is fine. A deactivated account is refused at once, even with a token that has not run out.</summary>
    private static async Task<IResult> SetActiveAsync(
        long id, bool active, string action, UfcxDbContext db, ClaimsPrincipal principal, SessionService sessions,
        HttpContext http, TimeProvider time)
    {
        var (user, problem) = await FindManageableAsync(id, db, principal);
        if (problem is not null) return problem;

        if (user!.IsActive != active)
        {
            user.IsActive = active;
            Audit(db, http, principal, time, action, user.Id);
            await using var tx = await db.Database.BeginTransactionAsync();
            await sessions.EndAllAsync(user);   // activating again must not bring old sign-ins back to life
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        return Results.NoContent();
    }
}
