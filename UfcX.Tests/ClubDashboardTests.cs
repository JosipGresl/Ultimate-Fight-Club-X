using UfcX.Core.Dashboard;

namespace UfcX.Tests;

public class ClubDashboardTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly IReadOnlyDictionary<long, DateOnly> Nobody = new Dictionary<long, DateOnly>();

    private static DashMember M(long id, string name = "Član", DateOnly? joined = null, DateOnly? paidUntil = null, string groups = "Boks") =>
        new(id, name, joined ?? new DateOnly(2025, 1, 1), paidUntil, groups);

    private static ClubDashboardData Run(
        IEnumerable<DashMember>? members = null, IEnumerable<DashGroup>? groups = null,
        IEnumerable<DashAttendance>? attendance = null, IReadOnlyDictionary<long, DateOnly>? lastPresent = null,
        IEnumerable<DashPayment>? payments = null) =>
        ClubDashboardCalculator.Calculate(Today, members ?? [], groups ?? [], attendance ?? [], lastPresent ?? Nobody, payments);

    [Fact]
    public void An_empty_club_has_zeros_and_empty_lists()
    {
        var data = Run(payments: []);
        Assert.Equal(0, data.ActiveMembers);
        Assert.Equal(0, data.NewThisMonth);
        Assert.Equal(0, data.FeesOverdue);
        Assert.Equal(0, data.FeesNoPayment);
        Assert.Equal(0m, data.RevenueThisMonth);
        Assert.Equal(6, data.RevenueByMonth!.Count);
        Assert.Equal(0, data.Groups.Count);
        Assert.Equal(0, data.Inactive.Count);
    }

    [Fact]
    public void Members_are_counted_and_the_new_ones_are_those_who_joined_this_month()
    {
        var data = Run(members: [M(1, joined: new DateOnly(2026, 12, 1)), M(2, joined: new DateOnly(2026, 12, 16)),
                                 M(3, joined: new DateOnly(2026, 11, 30)), M(4, joined: new DateOnly(2025, 12, 5))]);
        Assert.Equal(4, data.ActiveMembers);
        Assert.Equal(2, data.NewThisMonth);   // the same month of another year does not count
    }

    [Fact]
    public void Late_and_never_paid_are_counted_apart_and_a_paid_member_is_neither()
    {
        var data = Run(members: [
            M(1, paidUntil: new DateOnly(2026, 12, 15)),   // expired yesterday
            M(2, paidUntil: new DateOnly(2026, 12, 16)),   // still valid today
            M(3, paidUntil: null),
            M(4, paidUntil: new DateOnly(2026, 11, 1)),
            M(5, paidUntil: new DateOnly(2027, 3, 1))]);
        Assert.Equal(2, data.FeesOverdue);
        Assert.Equal(1, data.FeesNoPayment);
    }

    [Fact]
    public void A_group_shows_the_average_number_present_per_training_in_the_last_30_days()
    {
        var group = new DashGroup(7, "Boks", 5);
        var rows = new List<DashAttendance>
        {
            new(1, 7, 100, new DateOnly(2026, 12, 10), true), new(2, 7, 100, new DateOnly(2026, 12, 10), true), new(3, 7, 100, new DateOnly(2026, 12, 10), false),
            new(1, 7, 101, new DateOnly(2026, 12, 12), true), new(2, 7, 101, new DateOnly(2026, 12, 12), false),
            new(1, 8, 200, new DateOnly(2026, 12, 12), true)   // another group
        };
        var stat = Run(groups: [group], attendance: rows).Groups.Single();
        Assert.Equal(2, stat.Sessions);
        Assert.Equal(1.5, stat.AveragePresent);   // (2 + 1) / 2
        Assert.Equal(5, stat.MembersCount);
    }

    [Fact]
    public void A_group_without_trainings_has_no_average()
    {
        var stat = Run(groups: [new DashGroup(7, "Boks", 3)]).Groups.Single();
        Assert.Equal(0, stat.Sessions);
        Assert.Equal(0d, stat.AveragePresent);
    }

    [Fact]
    public void Only_the_last_30_days_count_for_a_group()
    {
        var rows = new List<DashAttendance>
        {
            new(1, 7, 1, new DateOnly(2026, 11, 16), true),   // exactly 30 days ago: counts
            new(1, 7, 2, new DateOnly(2026, 11, 15), true),   // 31 days ago: does not
            new(1, 7, 3, new DateOnly(2026, 12, 17), true)    // in the future: does not
        };
        Assert.Equal(1, Run(groups: [new DashGroup(7, "Boks", 1)], attendance: rows).Groups.Single().Sessions);
    }

    [Fact]
    public void Groups_are_listed_by_name()
    {
        var names = Run(groups: [new DashGroup(1, "Zeta", 0), new DashGroup(2, "alfa", 0), new DashGroup(3, "Beta", 0)]).Groups.Select(g => g.Name);
        Assert.Equal(["alfa", "Beta", "Zeta"], names.ToList());
    }

    [Fact]
    public void Inactive_means_joined_over_30_days_ago_and_not_present_since()
    {
        var since = Today.AddDays(-30);   // 2026-11-16
        var members = new List<DashMember>
        {
            M(1, "Nikad", joined: new DateOnly(2026, 1, 1)),
            M(2, "Davno", joined: new DateOnly(2026, 1, 1)),
            M(3, "Nedavno", joined: new DateOnly(2026, 1, 1)),
            M(4, "NovČlan", joined: Today.AddDays(-10)),
            M(5, "Granica", joined: new DateOnly(2026, 1, 1)),
            M(6, "PristupNaGranici", joined: since)
        };
        var last = new Dictionary<long, DateOnly>
        {
            [2] = new DateOnly(2026, 9, 1), [3] = new DateOnly(2026, 12, 1), [5] = since.AddDays(-1)
        };
        var inactive = Run(members: members, lastPresent: last).Inactive;
        Assert.Equal(["Nikad", "PristupNaGranici", "Davno", "Granica"], inactive.Select(i => i.FullName).ToList());
    }

    [Fact]
    public void Someone_present_exactly_30_days_ago_is_not_inactive()
    {
        var last = new Dictionary<long, DateOnly> { [1] = Today.AddDays(-30) };
        Assert.Equal(0, Run(members: [M(1)], lastPresent: last).Inactive.Count);
    }

    [Fact]
    public void Inactive_members_are_ordered_by_how_long_they_have_been_away_and_never_seen_first()
    {
        var members = new List<DashMember> { M(1, "B"), M(2, "A"), M(3, "C"), M(4, "D") };
        var last = new Dictionary<long, DateOnly> { [2] = new DateOnly(2026, 6, 1), [3] = new DateOnly(2026, 3, 1) };
        var inactive = Run(members: members, lastPresent: last).Inactive;
        Assert.Equal(["B", "D", "C", "A"], inactive.Select(i => i.FullName).ToList());   // never seen (B, D by name), then oldest
        Assert.Null(inactive[0].LastSeen);
        Assert.Equal(new DateOnly(2026, 3, 1), inactive[2].LastSeen);
    }

    [Fact]
    public void Revenue_is_summed_per_month_over_the_last_six_months()
    {
        var payments = new List<DashPayment>
        {
            new(new DateOnly(2026, 12, 1), 50m), new(new DateOnly(2026, 12, 16), 60m),
            new(new DateOnly(2026, 11, 30), 50m),
            new(new DateOnly(2026, 7, 31), 99m),    // before the window (Jul) -> window starts in Jul? 6 months: Jul..Dec
            new(new DateOnly(2026, 6, 30), 1000m),  // outside
            new(new DateOnly(2025, 12, 10), 777m)   // same month, other year: outside
        };
        var data = Run(payments: payments);
        Assert.Equal(110m, data.RevenueThisMonth);
        Assert.Equal([new DateOnly(2026, 7, 1), new DateOnly(2026, 8, 1), new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)],
            data.RevenueByMonth!.Select(m => m.Month).ToList());
        Assert.Equal([99m, 0m, 0m, 0m, 50m, 110m], data.RevenueByMonth!.Select(m => m.Amount).ToList());
    }

    [Fact]
    public void Without_payments_there_are_no_revenue_figures()
    {
        var data = Run(payments: null);
        Assert.Null(data.RevenueThisMonth);
        Assert.Null(data.RevenueByMonth);
    }
}
