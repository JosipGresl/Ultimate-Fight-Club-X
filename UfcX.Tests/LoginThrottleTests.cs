using System.Net;
using UfcX.Core.Auth;

namespace UfcX.Tests;

public class LoginThrottleTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly IPAddress Home = IPAddress.Parse("203.0.113.5");
    private static readonly IPAddress Elsewhere = IPAddress.Parse("198.51.100.7");

    private static void Fail(LoginThrottle t, int times, IPAddress address, string account = "ana@club.test")
    {
        for (var i = 0; i < times; i++) t.Failed(account, address);
    }

    [Fact] public void The_fifth_failure_from_one_address_makes_it_wait()
    {
        var t = new LoginThrottle(new Clock());
        Fail(t, 4, Home);
        Assert.True(t.MustWait("ana@club.test", Home) is null);
        Fail(t, 1, Home);
        Assert.Equal(LoginThrottle.Window, t.MustWait("ana@club.test", Home));
    }

    [Fact] public void The_owner_at_another_address_and_other_accounts_are_not_affected()
    {
        var t = new LoginThrottle(new Clock());
        Fail(t, 5, Elsewhere);
        Assert.True(t.MustWait("ana@club.test", Home) is null);
        Assert.True(t.MustWait("marko@club.test", Elsewhere) is null);
    }

    [Fact] public void Guessing_one_account_from_many_addresses_is_stopped_too()
    {
        var t = new LoginThrottle(new Clock());
        for (var i = 1; i <= 50; i++) t.Failed("ana@club.test", IPAddress.Parse($"198.51.100.{i}"));
        Assert.False(t.MustWait("ana@club.test", Home) is null);
    }

    [Fact] public void The_wait_ends_after_the_window()
    {
        var clock = new Clock();
        var t = new LoginThrottle(clock);
        Fail(t, 5, Home);
        clock.Now += LoginThrottle.Window - TimeSpan.FromSeconds(1);
        Assert.Equal(TimeSpan.FromSeconds(1), t.MustWait("ana@club.test", Home));
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.True(t.MustWait("ana@club.test", Home) is null);
        Fail(t, 1, Home);
        Assert.True(t.MustWait("ana@club.test", Home) is null);   // counting starts again
    }

    [Fact] public void The_right_password_clears_the_counter_of_that_address()
    {
        var t = new LoginThrottle(new Clock());
        Fail(t, 4, Home);
        t.Succeeded("ana@club.test", Home);
        Fail(t, 4, Home);
        Assert.True(t.MustWait("ana@club.test", Home) is null);
    }

    [Fact] public void Capital_letters_and_spaces_do_not_make_a_new_account()
    {
        var t = new LoginThrottle(new Clock());
        Fail(t, 5, Home, " ANA@Club.test ");
        Assert.False(t.MustWait("ana@club.test", Home) is null);
    }

    [Theory]
    [InlineData("203.0.113.5", "203.0.113.5")]
    [InlineData("::ffff:203.0.113.5", "203.0.113.5")]
    [InlineData("2001:db8:1:2:3:4:5:6", "2001:db8:1:2::/64")]
    public void Addresses_of_one_person_count_as_one(string address, string expected) =>
        Assert.Equal(expected, LoginThrottle.NormalizeAddress(IPAddress.Parse(address)));

    [Fact] public void A_flood_of_made_up_accounts_does_not_forget_the_one_under_attack()
    {
        var t = new LoginThrottle(new Clock());
        Fail(t, 5, Home);
        for (var i = 0; i < 30_000; i++) t.Failed($"x{i}@club.test", Elsewhere);
        Assert.False(t.MustWait("ana@club.test", Home) is null);
    }
}
