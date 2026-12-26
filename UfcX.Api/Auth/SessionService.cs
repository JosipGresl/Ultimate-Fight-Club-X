using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Auth;

/// <summary>
/// Starts, renews and ends sign-ins. A sign-in is a short access token (checked on every call) and a long refresh token
/// (used only to get the next access token).
/// </summary>
public class SessionService(UfcxDbContext db, TokenService tokens, TimeProvider time, IOptions<JwtOptions> options)
{
    /// <summary>A new sign-in, or the next pair of the same one when familyId is given. Saves to the database.</summary>
    public async Task<LoginResponse> IssueAsync(
        AppUser user, long clubId, IReadOnlyList<string> roles, Guid? familyId = null, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var (access, expires) = tokens.Create(user, clubId, roles);
        var (refresh, hash) = OpaqueTokens.Generate();

        // Expired rows are of no use to anyone; this keeps the table small without a separate job.
        await db.RefreshTokens.Where(t => t.UserId == user.Id && t.ExpiresAt <= now).ExecuteDeleteAsync(ct);

        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id, ClubId = clubId, FamilyId = familyId ?? Guid.NewGuid(), TokenHash = hash,
            CreatedAt = now, ExpiresAt = now.AddDays(options.Value.RefreshTokenDays)
        });
        await db.SaveChangesAsync(ct);

        return new LoginResponse(access, expires,
            new UserInfo(user.Id, user.Email, user.DisplayName, clubId, roles), refresh, user.MustChangePassword);
    }

    /// <summary>The next pair for a refresh token, or null when the person has to sign in again.</summary>
    public async Task<LoginResponse?> RenewAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return null;

        var hash = OpaqueTokens.Hash(refreshToken);
        var stored = await db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null) return null;

        var now = time.GetUtcNow();
        switch (RefreshRules.Check(now, stored.ExpiresAt, stored.UsedAt))
        {
            case RefreshOutcome.Stolen:
                await db.RefreshTokens.Where(t => t.FamilyId == stored.FamilyId).ExecuteDeleteAsync(ct);
                return null;
            case RefreshOutcome.Refuse:
                return null;
        }

        var user = await db.AppUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == stored.UserId && u.IsActive, ct);
        if (user is null) return null;

        // Read again, so a role that was given or taken away since the sign-in counts from now on.
        var roles = await db.ClubUserRoles.Where(r => r.UserId == user.Id && r.ClubId == stored.ClubId).Select(r => r.Role).ToListAsync(ct);
        if (roles.Count == 0) return null;

        await db.RefreshTokens.Where(t => t.Id == stored.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);

        return await IssueAsync(user, stored.ClubId, roles, stored.FamilyId, ct);
    }

    /// <summary>Signs out this phone only.</summary>
    public async Task EndAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        var hash = OpaqueTokens.Hash(refreshToken);
        var family = await db.RefreshTokens.Where(t => t.TokenHash == hash).Select(t => (Guid?)t.FamilyId).FirstOrDefaultAsync(ct);
        if (family is { } id) await db.RefreshTokens.Where(t => t.FamilyId == id).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Signs the account out everywhere, at once. The new version is saved by the caller together with the reason
    /// (a new password, a deactivation), so one cannot happen without the other.
    /// </summary>
    public async Task EndAllAsync(AppUser trackedUser, CancellationToken ct = default)
    {
        trackedUser.TokenVersion++;
        await db.RefreshTokens.Where(t => t.UserId == trackedUser.Id).ExecuteDeleteAsync(ct);
    }
}
