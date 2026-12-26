using UfcX.Client;

namespace UfcX.Tests;

public class MemberAccountsTests
{
    [Fact]
    public void The_row_says_the_role_the_address_and_whether_the_access_has_ended()
    {
        var account = new MemberAccountInfo(7, "ana@club.test", "Ana", "guardian", true);

        Assert.Equal("Skrbnik (roditelj) · ana@club.test", MemberAccountTexts.Details(account));
        Assert.Contains("istekao", MemberAccountTexts.Details(account with { HasAccess = false }));
    }

    [Fact]
    public void Removing_access_names_the_account_and_the_member()
    {
        var text = MemberAccountTexts.RemoveConfirm(new MemberAccountInfo(7, "ana@club.test", "Ana", "guardian", true), "Luka");

        Assert.Contains("Ana", text);
        Assert.Contains("Luka", text);
    }
}
