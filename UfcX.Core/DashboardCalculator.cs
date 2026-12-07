using Ultimate_Fight_Club_X.Models;

namespace Ultimate_Fight_Club_X.Helpers;

public sealed record MonthlyRevenue(DateTime Month, decimal Amount);

public sealed record GroupAttendance(string Group, int MembersCount, int Sessions, double AveragePerSession);

public sealed record InactiveMember(int MemberId, string FullName, string Group, DateTime? LastSeen);

public sealed record DashboardData(
    int ActiveMembers,
    int NewThisMonth,
    int OverdueOrUnpaid,
    decimal RevenueThisMonth,
    IReadOnlyList<MonthlyRevenue> RevenueByMonth,
    IReadOnlyList<GroupAttendance> Groups,
    IReadOnlyList<InactiveMember> Inactive);

public static class DashboardCalculator
{
    public const int InactiveAfterDays = 30;
    public const int RevenueMonths = 6;

    public static DashboardData Calculate(
        IEnumerable<Member> allMembers,
        IEnumerable<Payment> payments,
        IEnumerable<Attendance> attendance,
        IEnumerable<string> groups,
        DateTime today)
    {
        today = today.Date;
        var since = today.AddDays(-InactiveAfterDays);

        var members = allMembers.Where(m => m.LeaveDate is null).ToList();
        var paymentList = payments.ToList();
        var attendanceList = attendance.ToList();

        // Overdue or never paid, based on the latest payment of each member
        var latestValidUntil = paymentList
            .GroupBy(p => p.MemberId)
            .ToDictionary(g => g.Key, g => g.Max(p => p.ValidUntil));

        var overdue = members.Count(m =>
        {
            DateTime? validUntil = latestValidUntil.TryGetValue(m.Id, out var d) ? d : null;
            return FeeStatus.Get(validUntil, today) is FeeState.Overdue or FeeState.NoPayment;
        });

        // Revenue
        var revenueThisMonth = paymentList
            .Where(p => IsInMonth(p.PaymentDate, today))
            .Sum(p => p.Amount);

        var firstOfMonth = new DateTime(today.Year, today.Month, 1);
        var revenueByMonth = Enumerable.Range(0, RevenueMonths)
            .Select(i => firstOfMonth.AddMonths(-(RevenueMonths - 1 - i)))
            .Select(month => new MonthlyRevenue(
                month,
                paymentList.Where(p => IsInMonth(p.PaymentDate, month)).Sum(p => p.Amount)))
            .ToList();

        // Attendance per group in the last 30 days (active members only)
        var groupOf = members.ToDictionary(m => m.Id, m => m.Group);
        var recent = attendanceList
            .Where(a => a.Date >= since && groupOf.ContainsKey(a.MemberId))
            .ToList();

        var groupStats = groups.Select(g =>
        {
            var records = recent.Where(a => groupOf[a.MemberId] == g).ToList();
            var sessions = records.Select(a => a.Date.Date).Distinct().Count();
            var average = sessions == 0 ? 0 : records.Count / (double)sessions;
            return new GroupAttendance(g, members.Count(m => m.Group == g), sessions, average);
        }).ToList();

        // Inactive: joined at least 30 days ago and no attendance in the last 30 days
        var lastSeen = attendanceList
            .GroupBy(a => a.MemberId)
            .ToDictionary(g => g.Key, g => g.Max(a => a.Date));

        var inactive = members
            .Where(m => m.JoinDate.Date <= since
                        && (!lastSeen.TryGetValue(m.Id, out var seen) || seen < since))
            .Select(m => new InactiveMember(
                m.Id,
                m.FullName,
                m.Group,
                lastSeen.TryGetValue(m.Id, out var last) ? last : (DateTime?)null))
            .OrderBy(i => i.LastSeen ?? DateTime.MinValue)
            .ToList();

        return new DashboardData(
            members.Count,
            members.Count(m => IsInMonth(m.JoinDate, today)),
            overdue,
            revenueThisMonth,
            revenueByMonth,
            groupStats,
            inactive);
    }

    private static bool IsInMonth(DateTime date, DateTime month) =>
        date.Year == month.Year && date.Month == month.Month;
}