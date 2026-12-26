using UfcX.Core.Auth;

namespace UfcX.Tests;

public class WeakPasswordsTests
{
    [Theory]
    [InlineData("1234567890")]
    [InlineData("0987654321")]
    [InlineData("aaaaaaaaaa")]
    [InlineData("1212121212")]
    [InlineData("password123")]
    [InlineData("Lozinka2026!")]
    [InlineData("lozinkalozinka")]
    [InlineData("qwertzuiop")]
    [InlineData("UltimateFightClubX1")]
    [InlineData("Bjelovar43000")]
    [InlineData("ana.horvat@club.test")]
    [InlineData("ana.horvat123")]
    public void Passwords_everyone_tries_first_are_refused(string password) =>
        Assert.NotNull(PasswordRules.Validate(password, "ana.horvat@club.test"));

    [Theory]
    [InlineData("correct-horse-battery")]
    [InlineData("kišobran-tramvaj-limun")]
    [InlineData("Demo-lozinka-1")]
    [InlineData("xK9#mPq2vL")]
    [InlineData("moj pas voli trening")]
    public void Good_passwords_are_accepted(string password) =>
        Assert.Null(PasswordRules.Validate(password, "ana.horvat@club.test"));

    [Fact]
    public void A_temporary_password_always_passes()
    {
        for (var i = 0; i < 500; i++) Assert.Null(PasswordRules.Validate(TemporaryPasswords.Generate(), "ana@club.test"));
    }

    [Fact]
    public void A_short_name_in_the_address_does_not_block_half_of_all_passwords() =>
        Assert.Null(PasswordRules.Validate("banana-kruh-mlijeko", "ana@club.test"));
}
