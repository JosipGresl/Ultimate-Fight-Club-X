using UfcX.Core.Auth;

namespace UfcX.Tests;

public class MemberAccessTests
{
    [Theory]
    [InlineData("admin", MemberScope.AllInClub)]
    [InlineData("trainer", MemberScope.TrainedGroups)]
    [InlineData("member", MemberScope.LinkedOnly)]
    [InlineData("guardian", MemberScope.LinkedOnly)]
    [InlineData("owner", MemberScope.None)]
    public void Scope_follows_the_role(string role, MemberScope expected) =>
        Assert.Equal(expected, MemberAccess.ScopeFor([role]));

    [Fact] public void No_roles_means_no_access() =>
        Assert.Equal(MemberScope.None, MemberAccess.ScopeFor([]));

    [Fact] public void The_widest_role_wins()
    {
        Assert.Equal(MemberScope.AllInClub, MemberAccess.ScopeFor(["member", "admin"]));
        Assert.Equal(MemberScope.TrainedGroups, MemberAccess.ScopeFor(["guardian", "trainer"]));
    }

    [Theory]
    [InlineData("admin", true)]
    [InlineData("trainer", false)]
    [InlineData("member", false)]
    [InlineData("guardian", false)]
    public void Only_the_admin_sees_the_oib_and_manages_members(string role, bool expected)
    {
        Assert.Equal(expected, MemberAccess.CanSeeOib([role]));
        Assert.Equal(expected, MemberAccess.CanManage([role]));
    }

    [Fact] public void An_admin_who_is_also_a_member_still_sees_the_oib() =>
        Assert.True(MemberAccess.CanSeeOib(["member", "admin"]));
}
