using UfcX.Core.Auth;

namespace UfcX.Tests;

public class TemporaryPasswordsTests
{
    [Fact]
    public void A_temporary_password_has_the_fixed_length_and_passes_the_password_rules()
    {
        for (var i = 0; i < 200; i++)
        {
            var password = TemporaryPasswords.Generate();

            Assert.Equal(TemporaryPasswords.Length, password.Length);
            Assert.True(PasswordRules.Validate(password) is null);
        }
    }

    [Fact]
    public void Only_characters_that_cannot_be_mistaken_for_each_other_are_used()
    {
        for (var i = 0; i < 200; i++)
            foreach (var c in TemporaryPasswords.Generate())
                Assert.True(TemporaryPasswords.Alphabet.Contains(c));

        foreach (var confusing in "01OlI")
            Assert.False(TemporaryPasswords.Alphabet.Contains(confusing));
    }

    [Fact]
    public void The_alphabet_has_no_repeated_characters()
    {
        Assert.Equal(TemporaryPasswords.Alphabet.Length, TemporaryPasswords.Alphabet.Distinct().Count());
    }

    [Fact]
    public void Two_passwords_are_not_the_same()
    {
        var seen = new HashSet<string>();
        for (var i = 0; i < 500; i++) seen.Add(TemporaryPasswords.Generate());

        Assert.Equal(500, seen.Count);
    }

    [Fact]
    public void Every_character_of_the_alphabet_gets_used_over_many_passwords()
    {
        var used = new HashSet<char>();
        for (var i = 0; i < 2000; i++) foreach (var c in TemporaryPasswords.Generate()) used.Add(c);

        Assert.Equal(TemporaryPasswords.Alphabet.Length, used.Count);
    }
}
