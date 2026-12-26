using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Documents;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Members;

/// <summary>
/// "Delete my data" for a former member. The person disappears: name, OIB, date of birth, scans, consents, exams,
/// notices, invitations and the accounts that existed only for them. What the club needs for its books stays without a
/// name: payments, membership periods and attendance. There is no way back.
/// </summary>
public static class MemberAnonymization
{
    public const string AnonymousName = "Anonimizirani član";

    public static void MapMemberAnonymizationEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/members/{id:long}/anonymize", Anonymize).RequireAuthorization("Admin");

    private static async Task<IResult> Anonymize(
        long id, UfcxDbContext db, IFileStore store, IPasswordHasher<AppUser> hasher, ClaimsPrincipal user, HttpContext http,
        TimeProvider time, ILoggerFactory logs, CancellationToken ct)
    {
        var clubId = user.GetClubId();
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == id && m.ClubId == clubId, ct);
        if (member is null) return Results.NotFound();
        if (member.LeftOn is null)
            return Results.Problem(title: "Prvo završi članstvo. Anonimizirati se može samo bivši član.", statusCode: StatusCodes.Status409Conflict);
        if (member.AnonymizedAt is not null)
            return Results.Problem(title: "Podaci ovog člana su već anonimizirani.", statusCode: StatusCodes.Status409Conflict);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Exams and consents rest on the documents, so they go first.
        await db.Set<MedicalExam>().Where(e => e.ClubId == clubId && e.MemberId == id).ExecuteDeleteAsync(ct);
        await db.Set<MemberConsent>().Where(c => c.ClubId == clubId && c.MemberId == id).ExecuteDeleteAsync(ct);
        var keys = await db.Set<Document>().Where(d => d.ClubId == clubId && d.MemberId == id).Select(d => d.StorageKey).ToListAsync(ct);
        await db.Set<Document>().Where(d => d.ClubId == clubId && d.MemberId == id).ExecuteDeleteAsync(ct);

        // Notices and invitations carry the name or the e-mail address.
        await db.Notifications.Where(n => n.ClubId == clubId && n.MemberId == id).ExecuteDeleteAsync(ct);
        await db.Invitations.Where(i => i.ClubId == clubId && i.MemberId == id).ExecuteDeleteAsync(ct);
        await db.CompetitionEntries.Where(e => e.ClubId == clubId && e.MemberId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.ResultNote, (string?)null), ct);

        var linkedUserIds = await db.MemberUserLinks.Where(l => l.ClubId == clubId && l.MemberId == id).Select(l => l.UserId).ToListAsync(ct);
        foreach (var userId in linkedUserIds)
        {
            await MemberAccountEndpoints.RemoveLinkAsync(db, clubId, id, userId, ct);
            if (!await db.ClubUserRoles.AnyAsync(r => r.UserId == userId, ct))   // nobody's parent, trainer or admin any more
                await EraseAccountAsync(db, hasher, userId, ct);
        }

        member.FullName = AnonymousName;
        member.Oib = null;
        member.DateOfBirth = null;
        member.MembershipCategory = null;
        member.AnonymizedAt = time.GetUtcNow();
        db.Audit(http, user, time, "member.anonymize", "member", id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // The files last: if the database had refused, nothing would be lost. A file that cannot be deleted now is
        // written to the server log with its key, because health data must not stay behind unnoticed.
        var log = logs.CreateLogger("Anonymization");
        foreach (var key in keys)
        {
            try { await store.DeleteAsync(key, CancellationToken.None); }
            catch (ArgumentException) { }   // a key that never had a file (demo data)
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogError(ex, "The scan {StorageKey} of an anonymized member could not be deleted. Delete it by hand.", key);
            }
        }
        return Results.NoContent();
    }

    /// <summary>The row stays because payments and the audit log point to it, but nothing in it leads to a person.</summary>
    private static async Task EraseAccountAsync(UfcxDbContext db, IPasswordHasher<AppUser> hasher, long userId, CancellationToken ct)
    {
        await db.RefreshTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);
        await db.PushDevices.Where(d => d.UserId == userId).ExecuteDeleteAsync(ct);
        await db.Notifications.Where(n => n.RecipientUserId == userId).ExecuteDeleteAsync(ct);

        var account = await db.AppUsers.FirstAsync(u => u.Id == userId, ct);
        account.Email = $"obrisan-{userId}@anonymized.invalid";
        account.DisplayName = "Obrisani korisnik";
        account.PasswordHash = hasher.HashPassword(account, OpaqueTokens.Generate().Token);
        account.IsActive = false;
        account.EmailConfirmedAt = null;
        account.LastLoginAt = null;
        account.TokenVersion++;
    }
}
