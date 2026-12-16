using UfcX.Core.Fees;

namespace UfcX.Core.Dashboard;

/// <summary>A current member, with where their membership stands (no database types).</summary>
public sealed record DashMember(long Id, string FullName, DateOnly JoinedOn, DateOnly? PaidUntil, string Groups);

public sealed record DashGroup(long Id, string Name, int MembersCount);

/// <summary>One attendance record; Day is the local day of the training.</summary>
public sealed record DashAttendance(long MemberId, long GroupId, long SessionId, DateOnly Day, bool Present);

public sealed record DashPayment(DateOnly PaidOn, decimal Amount);

public sealed record DashRevenueMonth(DateOnly Month, decimal Amount);

public sealed record DashGroupActivity(long GroupId, string Name, int MembersCount, int Sessions, double AveragePresent);

public sealed record DashInactiveMember(long MemberId, string FullName, string Groups, DateOnly? LastSeen);

/// <summary>Revenue figures are null when the account must not see money (a trainer).</summary>
public sealed record ClubDashboardData(
    int ActiveMembers,
    int NewThisMonth,
    int FeesOverdue,
    int FeesNoPayment,
    decimal? RevenueThisMonth,
    string Currency,
    List<DashRevenueMonth>? RevenueByMonth,
    List<DashGroupActivity> Groups,
    List<DashInactiveMember> Inactive);

public static class ClubDashboardCalculator
{
    public const int InactiveAfterDays = 30;
    public const int RevenueMonths = 6;

    /// <param name="attendance">Only the records of the last <see cref="InactiveAfterDays"/> days are needed.</param>
    /// <param name="lastPresent">The latest day each member was present, ever.</param>
    /// <param name="payments">Succeeded payments; null when the account must not see amounts.</param>
    public static ClubDashboardData Calculate(
        DateOnly today,
        IEnumerable<DashMember> members,
        IEnumerable<DashGroup> groups,
        IEnumerable<DashAttendance> attendance,
        IReadOnlyDictionary<long, DateOnly> lastPresent,
        IEnumerable<DashPayment>? payments,
        string currency = "EUR")
    {
        var since = today.AddDays(-InactiveAfterDays);
        var memberList = members.ToList();

        // fees: the same standing rule the API uses for one member
        var standings = memberList.Select(m => PeriodRules.Standing(today, m.PaidUntil)).ToList();

        // attendance per group over the last 30 days
        var recent = attendance.Where(a => a.Day >= since && a.Day <= today).ToList();
        var groupStats = groups
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var rows = recent.Where(a => a.GroupId == g.Id).ToList();
                var sessions = rows.Select(a => a.SessionId).Distinct().Count();
                var present = rows.Count(a => a.Present);
                return new DashGroupActivity(g.Id, g.Name, g.MembersCount, sessions, sessions == 0 ? 0 : present / (double)sessions);
            })
            .ToList();

        // inactive: joined at least 30 days ago and not present in the last 30 days
        var inactive = memberList
            .Where(m => m.JoinedOn <= since && (!lastPresent.TryGetValue(m.Id, out var seen) || seen < since))
            .Select(m => new DashInactiveMember(m.Id, m.FullName, m.Groups,
                lastPresent.TryGetValue(m.Id, out var last) ? last : null))
            .OrderBy(i => i.LastSeen ?? DateOnly.MinValue)
            .ThenBy(i => i.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        decimal? revenueThisMonth = null;
        List<DashRevenueMonth>? byMonth = null;
        if (payments is not null)
        {
            var list = payments.ToList();
            var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
            byMonth = Enumerable.Range(0, RevenueMonths)
                .Select(i => firstOfMonth.AddMonths(-(RevenueMonths - 1 - i)))
                .Select(month => new DashRevenueMonth(month, list.Where(p => SameMonth(p.PaidOn, month)).Sum(p => p.Amount)))
                .ToList();
            revenueThisMonth = byMonth[^1].Amount;
        }

        return new ClubDashboardData(
            memberList.Count,
            memberList.Count(m => SameMonth(m.JoinedOn, today)),
            standings.Count(s => s == MembershipStanding.Expired),
            standings.Count(s => s == MembershipStanding.None),
            revenueThisMonth,
            currency,
            byMonth,
            groupStats,
            inactive);
    }

    private static bool SameMonth(DateOnly a, DateOnly b) => a.Year == b.Year && a.Month == b.Month;
}
