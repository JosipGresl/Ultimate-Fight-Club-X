using UfcX.Core.Auth;

namespace UfcX.Core.Fees;

/// <summary>What the pricing rules need to know about a fee plan (no database types).</summary>
public record FeePlanInfo(long Id, int MinSports, int? MaxSports, decimal Amount, string Currency,
    int PeriodMonths, DateOnly ValidFrom, DateOnly? ValidUntil);

public static class FeePlanSelector
{
    /// <summary>The number of different sports, not groups: two groups of the same sport count once.</summary>
    public static int CountDistinctSports(IEnumerable<long> sportIds) => sportIds.Distinct().Count();

    /// <summary>
    /// The plan that applies on a day to someone training in that many sports, or null when none does.
    /// The database refuses overlapping plans, so at most one should match; if data ever allows
    /// two, the plan that started later wins so the answer is still predictable.
    /// </summary>
    public static FeePlanInfo? Select(IEnumerable<FeePlanInfo> plans, int sportsCount, DateOnly day) =>
        plans
            .Where(p => p.ValidFrom <= day && (p.ValidUntil is null || day <= p.ValidUntil))
            .Where(p => sportsCount >= p.MinSports && (p.MaxSports is null || sportsCount <= p.MaxSports))
            .OrderByDescending(p => p.ValidFrom).ThenByDescending(p => p.Id)
            .FirstOrDefault();
}

public enum MembershipStanding
{
    /// <summary>Never paid.</summary>
    None,
    Active,
    /// <summary>Active, but ends within the warning window.</summary>
    ExpiringSoon,
    Expired
}

public static class PeriodRules
{
    /// <summary>
    /// The dates of the next membership period. It starts the day after the paid-until date while that
    /// is today or later, so there is no gap and no overlap; if the last period already ended, it starts today
    /// (which is also the day after it when it ended yesterday).
    /// It lasts the given number of months, ending the day before the same date a month later.
    /// </summary>
    public static (DateOnly From, DateOnly Until) Next(DateOnly today, DateOnly? paidUntil, int months)
    {
        var from = paidUntil is { } until && until >= today ? until.AddDays(1) : today;
        return (from, from.AddMonths(months).AddDays(-1));
    }

    public static MembershipStanding Standing(DateOnly today, DateOnly? paidUntil, int warnDays = 7)
    {
        if (paidUntil is not { } until) return MembershipStanding.None;
        if (until < today) return MembershipStanding.Expired;
        return until.DayNumber - today.DayNumber <= warnDays ? MembershipStanding.ExpiringSoon : MembershipStanding.Active;
    }

    /// <summary>Days left including the last day; negative once expired, null if never paid.</summary>
    public static int? DaysLeft(DateOnly today, DateOnly? paidUntil) =>
        paidUntil is { } until ? until.DayNumber - today.DayNumber : null;
}

public static class FeeAccess
{
    /// <summary>Only admin collects money, issues membership periods and creates plans.</summary>
    public static bool CanManage(IEnumerable<string> roles) => roles.Contains(ClubRoles.Admin);

    /// <summary>Admins and trainers see who has paid and who has not (a trainer only for members of their own groups).</summary>
    public static bool CanSeeOverview(IEnumerable<string> roles) =>
        roles.Contains(ClubRoles.Admin) || roles.Contains(ClubRoles.Trainer);

    /// <summary>A trainer sees whether someone has paid, but not how much.</summary>
    public static bool CanSeeAmounts(IEnumerable<string> roles) =>
        roles.Contains(ClubRoles.Admin) || roles.Contains(ClubRoles.Member) || roles.Contains(ClubRoles.Guardian);
}
