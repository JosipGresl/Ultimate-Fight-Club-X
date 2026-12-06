using Ultimate_Fight_Club_X.Helpers;

namespace UfcX.Tests;

public class OibValidatorTests
{
    // Synthetic numbers generated with the OIB algorithm (ISO 7064, MOD 11,10).
    // They are not tied to any real person.
    [Theory]
    [InlineData("52601815906")]
    [InlineData("83016613185")]
    [InlineData("60913909966")]
    [InlineData("94821993514")]
    [InlineData("00000000010")] // control digit calculated as 10 must become 0
    public void Accepts_valid_oib(string oib)
    {
        Assert.True(OibValidator.IsValid(oib));
    }

    [Theory]
    [InlineData("52601815906")]
    [InlineData("83016613185")]
    [InlineData("60913909966")]
    [InlineData("94821993514")]
    public void Rejects_oib_with_wrong_control_digit(string oib)
    {
        var last = oib[^1] - '0';
        var wrong = oib[..10] + ((last + 1) % 10);

        Assert.False(OibValidator.IsValid(wrong));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1234567890")]    // 10 digits
    [InlineData("526018159066")]  // 12 digits
    [InlineData("5260181590a")]   // letter
    [InlineData("5260181590 ")]   // trailing space
    [InlineData("52601-81590")]   // separator
    [InlineData("５２６０１８１５９０６")] // fullwidth digits
    public void Rejects_malformed_input(string? oib)
    {
        Assert.False(OibValidator.IsValid(oib));
    }
}