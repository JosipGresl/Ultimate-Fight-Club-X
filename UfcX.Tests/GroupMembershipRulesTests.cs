using UfcX.Core.Auth;

namespace UfcX.Tests;

public class GroupMembershipRulesTests
{
    private static readonly DateOnly Today = new(2026, 6, 10);

    [Fact]
    public void Only_an_admin_manages()
    {
        Assert.True(GroupMembershipRules.CanManage(new[] { "admin" }));
        Assert.True(GroupMembershipRules.CanManage(new[] { "member", "admin" }));
        Assert.False(GroupMembershipRules.CanManage(new[] { "trainer" }));
        Assert.False(GroupMembershipRules.CanManage(new[] { "member", "guardian" }));
        Assert.False(GroupMembershipRules.CanManage(new string[0]));
    }

    [Fact]
    public void Admins_and_trainers_may_view_but_members_and_guardians_may_not()
    {
        Assert.True(GroupMembershipRules.CanView(new[] { "admin" }));
        Assert.True(GroupMembershipRules.CanView(new[] { "trainer" }));
        Assert.False(GroupMembershipRules.CanView(new[] { "member" }));
        Assert.False(GroupMembershipRules.CanView(new[] { "guardian" }));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_sport_needs_a_name(string? name) => Assert.NotNull(GroupMembershipRules.ValidateSportName(name));

    [Fact]
    public void A_sport_name_may_be_at_most_100_characters_after_trimming()
    {
        Assert.Null(GroupMembershipRules.ValidateSportName("BJJ"));
        Assert.Null(GroupMembershipRules.ValidateSportName(new string('a', 100)));
        Assert.Null(GroupMembershipRules.ValidateSportName("  " + new string('a', 100) + "  "));
        Assert.NotNull(GroupMembershipRules.ValidateSportName(new string('a', 101)));
    }

    [Fact]
    public void Joining_today_or_earlier_is_fine_but_not_in_the_future()
    {
        Assert.Null(GroupMembershipRules.ValidateJoin(Today, Today));
        Assert.Null(GroupMembershipRules.ValidateJoin(Today.AddDays(-400), Today));
        Assert.NotNull(GroupMembershipRules.ValidateJoin(Today.AddDays(1), Today));
    }

    [Fact]
    public void Leaving_the_same_day_as_joining_is_allowed()
    {
        Assert.Null(GroupMembershipRules.ValidateLeave(Today, Today, Today));
        Assert.Null(GroupMembershipRules.ValidateLeave(Today.AddDays(-30), Today.AddDays(-1), Today));
    }

    [Fact]
    public void Leaving_before_joining_or_in_the_future_is_refused()
    {
        Assert.NotNull(GroupMembershipRules.ValidateLeave(Today.AddDays(-5), Today.AddDays(-6), Today));
        Assert.NotNull(GroupMembershipRules.ValidateLeave(Today.AddDays(-5), Today.AddDays(1), Today));
    }
}
