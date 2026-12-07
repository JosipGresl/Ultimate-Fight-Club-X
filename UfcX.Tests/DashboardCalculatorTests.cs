using Ultimate_Fight_Club_X.Helpers;
using Ultimate_Fight_Club_X.Models;

namespace UfcX.Tests;

public class DashboardCalculatorTests
{
    private static readonly DateTime Today = new(2026, 11, 15);
    private static readonly string[] Groups = { "BJJ", "Boks" };

    private static DateTime DaysAgo(int days) => Today.AddDays(-days);

    private static Member NewMember(int id, string group = "BJJ", int joinedDaysAgo = 100, bool left = false) => new()
    {
        Id = id,
        FullName = $"Member {id}",
        Group = group,
        JoinDate = DaysAgo(joinedDaysAgo),
        LeaveDate = left ? DaysAgo(1) : (DateTime?)null
    };

    private static Payment NewPayment(int memberId, DateTime validUntil, DateTime? paidOn = null, decimal amount = 50m) => new()
    {
        MemberId = memberId,
        Amount = amount,
        PaymentDate = paidOn ?? Today,
        ValidUntil = validUntil
    };

    private static Attendance NewAttendance(int memberId, int daysAgo) => new()
    {
        MemberId = memberId,
        Date = DaysAgo(daysAgo)
    };

    private static DashboardData Calculate(
        IEnumerable<Member> members,
        IEnumerable<Payment>? payments = null,
        IEnumerable<Attendance>? attendance = null,
        DateTime? today = null) =>
        DashboardCalculator.Calculate(
            members,
            payments ?? Array.Empty<Payment>(),
            attendance ?? Array.Empty<Attendance>(),
            Groups,
            today ?? Today);

    // ---------- Empty input ----------

    [Fact]
    public void Empty_input_gives_zeroes_and_does_not_throw()
    {
        var data = Calculate(Array.Empty<Member>());

        Assert.Equal(0, data.ActiveMembers);
        Assert.Equal(0, data.NewThisMonth);
        Assert.Equal(0, data.OverdueOrUnpaid);
        Assert.Equal(0m, data.RevenueThisMonth);
        Assert.Equal(6, data.RevenueByMonth.Count);
        Assert.All(data.RevenueByMonth, x => Assert.Equal(0m, x.Amount));
        Assert.Equal(2, data.Groups.Count);
        Assert.Empty(data.Inactive);
    }

    // ---------- Members ----------

    [Fact]
    public void Former_members_are_not_counted_as_active()
    {
        var data = Calculate(new[] { NewMember(1), NewMember(2, left: true) });

        Assert.Equal(1, data.ActiveMembers);
    }

    [Theory]
    [InlineData(0, true)]    // joined today
    [InlineData(14, true)]   // 1 November
    [InlineData(15, false)]  // 31 October
    public void New_this_month_counts_members_who_joined_in_the_current_month(int joinedDaysAgo, bool counted)
    {
        var data = Calculate(new[] { NewMember(1, joinedDaysAgo: joinedDaysAgo) });

        Assert.Equal(counted ? 1 : 0, data.NewThisMonth);
    }

    // ---------- Overdue fees ----------

    [Fact]
    public void Overdue_counts_expired_and_never_paid_members_only()
    {
        var members = new[] { NewMember(1), NewMember(2), NewMember(3), NewMember(4) };
        var payments = new[]
        {
            NewPayment(2, Today.AddDays(-1)),  // expired yesterday
            NewPayment(3, Today.AddDays(3)),   // due soon, not a problem yet
            NewPayment(4, Today.AddDays(30))   // paid
        };
        // member 1 has never paid

        var data = Calculate(members, payments);

        Assert.Equal(2, data.OverdueOrUnpaid);
    }

    [Fact]
    public void Overdue_uses_the_latest_payment_of_a_member()
    {
        var payments = new[]
        {
            NewPayment(1, Today.AddDays(-30)),  // old payment, expired
            NewPayment(1, Today.AddDays(30))    // newer payment, still valid
        };

        var data = Calculate(new[] { NewMember(1) }, payments);

        Assert.Equal(0, data.OverdueOrUnpaid);
    }

    [Fact]
    public void Former_members_are_not_counted_as_overdue()
    {
        var data = Calculate(new[] { NewMember(1, left: true) });

        Assert.Equal(0, data.OverdueOrUnpaid);
    }

    // ---------- Revenue ----------

    [Fact]
    public void Revenue_this_month_sums_payments_by_payment_date()
    {
        var payments = new[]
        {
            NewPayment(1, Today, paidOn: new DateTime(2026, 11, 14), amount: 50m),
            NewPayment(1, Today, paidOn: new DateTime(2026, 11, 1), amount: 20m),
            NewPayment(1, Today, paidOn: new DateTime(2026, 10, 31), amount: 100m)  // previous month
        };

        var data = Calculate(new[] { NewMember(1) }, payments);

        Assert.Equal(70m, data.RevenueThisMonth);
    }

    [Fact]
    public void Revenue_by_month_covers_six_months_oldest_first()
    {
        var payments = new[]
        {
            NewPayment(1, Today, paidOn: new DateTime(2026, 9, 16), amount: 30m),
            NewPayment(1, Today, paidOn: new DateTime(2026, 11, 2), amount: 50m),
            NewPayment(1, Today, paidOn: new DateTime(2026, 4, 29), amount: 999m)   // older than six months
        };

        var data = Calculate(new[] { NewMember(1) }, payments);

        Assert.Equal(6, data.RevenueByMonth.Count);
        Assert.Equal(new DateTime(2026, 6, 1), data.RevenueByMonth[0].Month);
        Assert.Equal(new DateTime(2026, 11, 1), data.RevenueByMonth[^1].Month);
        Assert.Equal(30m, data.RevenueByMonth.Single(x => x.Month == new DateTime(2026, 9, 1)).Amount);
        Assert.Equal(0m, data.RevenueByMonth.Single(x => x.Month == new DateTime(2026, 10, 1)).Amount);
        Assert.Equal(50m, data.RevenueByMonth.Single(x => x.Month == new DateTime(2026, 11, 1)).Amount);
        Assert.Equal(80m, data.RevenueByMonth.Sum(x => x.Amount));
    }

    [Fact]
    public void Revenue_by_month_works_across_a_year_boundary()
    {
        var data = Calculate(new[] { NewMember(1) }, today: new DateTime(2027, 1, 20));

        Assert.Equal(new DateTime(2026, 8, 1), data.RevenueByMonth[0].Month);
        Assert.Equal(new DateTime(2027, 1, 1), data.RevenueByMonth[^1].Month);
    }

    // ---------- Attendance per group ----------

    [Fact]
    public void Group_average_is_people_per_training_day()
    {
        var members = new[]
        {
            NewMember(1), NewMember(2), NewMember(3),
            NewMember(4, group: "Boks")
        };
        var attendance = new[]
        {
            NewAttendance(1, 1), NewAttendance(2, 1),  // yesterday: 2 people
            NewAttendance(1, 2)                         // day before: 1 person
        };

        var data = Calculate(members, attendance: attendance);

        var bjj = data.Groups.Single(g => g.Group == "BJJ");
        Assert.Equal(3, bjj.MembersCount);
        Assert.Equal(2, bjj.Sessions);
        Assert.Equal(1.5, bjj.AveragePerSession, 5);

        var boks = data.Groups.Single(g => g.Group == "Boks");
        Assert.Equal(1, boks.MembersCount);
        Assert.Equal(0, boks.Sessions);
        Assert.Equal(0.0, boks.AveragePerSession, 5);
    }

    [Fact]
    public void Attendance_of_former_members_or_unknown_groups_is_ignored()
    {
        var members = new[]
        {
            NewMember(1),
            NewMember(5, left: true),
            NewMember(6, group: "Kids")   // not in the configured group list
        };
        var attendance = new[]
        {
            NewAttendance(1, 31),  // outside the 30-day window
            NewAttendance(5, 1),   // former member
            NewAttendance(6, 1)    // group that is not listed
        };

        var data = Calculate(members, attendance: attendance);

        Assert.Equal(2, data.Groups.Count);
        Assert.Equal(0, data.Groups.Single(g => g.Group == "BJJ").Sessions);
    }

    [Theory]
    [InlineData(30, 1)]  // exactly 30 days ago is still inside the window
    [InlineData(31, 0)]
    public void Group_attendance_window_is_thirty_days(int daysAgo, int expectedSessions)
    {
        var data = Calculate(new[] { NewMember(1) }, attendance: new[] { NewAttendance(1, daysAgo) });

        Assert.Equal(expectedSessions, data.Groups.Single(g => g.Group == "BJJ").Sessions);
    }

    // ---------- Inactive members ----------

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, false)]  // exactly 30 days ago does not count as inactive
    [InlineData(31, true)]
    public void Inactive_depends_on_last_attendance(int lastAttendanceDaysAgo, bool expectedInactive)
    {
        var data = Calculate(
            new[] { NewMember(1) },
            attendance: new[] { NewAttendance(1, lastAttendanceDaysAgo) });

        Assert.Equal(expectedInactive, data.Inactive.Count == 1);
    }

    [Theory]
    [InlineData(29, false)]  // too new to judge
    [InlineData(30, true)]
    [InlineData(31, true)]
    public void Member_without_any_attendance_is_inactive_only_after_thirty_days(int joinedDaysAgo, bool expectedInactive)
    {
        var data = Calculate(new[] { NewMember(1, joinedDaysAgo: joinedDaysAgo) });

        Assert.Equal(expectedInactive, data.Inactive.Count == 1);
    }

    [Fact]
    public void Former_members_are_never_inactive()
    {
        var data = Calculate(new[] { NewMember(1, left: true) });

        Assert.Empty(data.Inactive);
    }

    [Fact]
    public void Inactive_members_are_sorted_by_longest_absence_first()
    {
        var members = new[] { NewMember(1), NewMember(2), NewMember(3) };
        var attendance = new[]
        {
            NewAttendance(1, 40),
            NewAttendance(3, 35)
            // member 2 has never attended
        };

        var data = Calculate(members, attendance: attendance);

        Assert.Equal(new[] { 2, 1, 3 }, data.Inactive.Select(i => i.MemberId).ToArray());
        Assert.Null(data.Inactive[0].LastSeen);
        Assert.Equal(DaysAgo(40), data.Inactive[1].LastSeen);
    }
}