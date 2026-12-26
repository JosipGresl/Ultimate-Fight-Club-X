using UfcX.Client;

namespace UfcX.Tests;

public class AnonymizeRulesTests
{
    private static MemberDetail Member(DateOnly? leftOn, bool anonymized = false) =>
        new(1, "Ana Horvat", new DateOnly(1995, 5, 5), new DateOnly(2025, 1, 1), leftOn, null, null, anonymized);

    [Fact]
    public void Only_an_admin_only_a_former_member_and_only_once()
    {
        var left = new DateOnly(2026, 1, 1);
        Assert.True(MemberRules.CanAnonymize(true, Member(left)));
        Assert.False(MemberRules.CanAnonymize(false, Member(left)));
        Assert.False(MemberRules.CanAnonymize(true, Member(null)));
        Assert.False(MemberRules.CanAnonymize(true, Member(left, anonymized: true)));
    }

    [Theory]
    [InlineData("Ana Horvat", true)]
    [InlineData("  ana horvat ", true)]
    [InlineData("Ana", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_name_has_to_be_typed_in_full(string? typed, bool expected) =>
        Assert.Equal(expected, MemberRules.ConfirmsName(typed, "Ana Horvat"));
}
