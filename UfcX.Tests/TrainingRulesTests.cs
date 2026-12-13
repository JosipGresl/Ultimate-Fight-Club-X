using UfcX.Core.Auth;

namespace UfcX.Tests;

public class TrainingRulesTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 2, 18, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("present", true)]
    [InlineData("absent", true)]
    [InlineData("excused", true)]
    [InlineData("late", false)]
    [InlineData("Present", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_three_statuses_are_valid(string? status, bool expected) =>
        Assert.Equal(expected, AttendanceStatuses.IsValid(status));

    [Fact] public void A_normal_session_is_accepted() =>
        Assert.Null(SessionRules.Validate(Start, Start.AddHours(1.5)));

    [Fact] public void A_session_of_exactly_six_hours_is_accepted() =>
        Assert.Null(SessionRules.Validate(Start, Start.AddHours(6)));

    [Fact] public void A_session_longer_than_six_hours_is_refused() =>
        Assert.NotNull(SessionRules.Validate(Start, Start.AddHours(6).AddMinutes(1)));

    [Fact] public void A_session_that_ends_when_it_starts_is_refused() =>
        Assert.NotNull(SessionRules.Validate(Start, Start));

    [Fact] public void A_session_that_ends_before_it_starts_is_refused() =>
        Assert.NotNull(SessionRules.Validate(Start, Start.AddMinutes(-1)));

    [Theory]
    [InlineData("2026-01-10", null, "2026-01-09", false)]   // before joining
    [InlineData("2026-01-10", null, "2026-01-10", true)]    // the joining day counts
    [InlineData("2026-01-10", null, "2027-05-05", true)]    // still a member
    [InlineData("2026-01-10", "2026-02-01", "2026-02-01", true)]   // the leaving day counts
    [InlineData("2026-01-10", "2026-02-01", "2026-02-02", false)]  // after leaving
    public void Membership_of_a_group_is_checked_by_date(string joined, string? left, string day, bool expected) =>
        Assert.Equal(expected, AttendanceRules.WasInGroupOn(
            DateOnly.Parse(joined), left is null ? null : DateOnly.Parse(left), DateOnly.Parse(day)));

    [Theory]
    [InlineData("admin", true)]
    [InlineData("trainer", true)]
    [InlineData("member", false)]
    [InlineData("guardian", false)]
    public void Admins_and_trainers_record_attendance(string role, bool expected) =>
        Assert.Equal(expected, AttendanceRules.CanRecord([role]));

    [Fact] public void Only_admins_create_groups()
    {
        Assert.True(AttendanceRules.CanCreateGroups(["admin"]));
        Assert.False(AttendanceRules.CanCreateGroups(["trainer"]));
    }
}
