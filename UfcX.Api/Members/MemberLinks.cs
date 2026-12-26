using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Members;

/// <summary>
/// Which accounts may act for which member right now. A row in member_user_links is not enough: a guardian's access
/// ends on the child's 18th birthday, and everybody's access ends when the member leaves the club. Every place that asks
/// "is this account linked to this member" goes through here, so the rule cannot be forgotten in one of them.
/// </summary>
public static class MemberLinks
{
    /// <summary>Someone born after this day is still a minor on the given day (the same rule as AgeRules.IsMinor).</summary>
    public static DateOnly MinorIfBornAfter(DateOnly today) => today.AddYears(-AgeRules.AdultAge);

    public static IQueryable<MemberUserLink> Active(UfcxDbContext db, long clubId)
    {
        var cutoff = MinorIfBornAfter(DateOnly.FromDateTime(DateTime.UtcNow));
        return db.MemberUserLinks.Where(l =>
            l.ClubId == clubId && l.Member.LeftOn == null &&
            (l.AccessAs == ClubRoles.Member || l.Member.DateOfBirth > cutoff));
    }

    public static Task<bool> IsLinkedAsync(UfcxDbContext db, long clubId, long memberId, long userId, CancellationToken ct = default) =>
        Active(db, clubId).AnyAsync(l => l.MemberId == memberId && l.UserId == userId, ct);
}
