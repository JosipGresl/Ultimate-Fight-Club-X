using UfcX.Core.Auth;

namespace UfcX.Tests;

public class AuthRulesTests
{
    // ----- InvitePolicy
    [Theory]
    [InlineData("admin", "admin", true)]
    [InlineData("admin", "trainer", true)]
    [InlineData("admin", "member", true)]
    [InlineData("admin", "guardian", true)]
    [InlineData("admin", "owner", false)]
    [InlineData("trainer", "member", true)]
    [InlineData("trainer", "guardian", true)]
    [InlineData("trainer", "trainer", false)]
    [InlineData("trainer", "admin", false)]
    [InlineData("member", "member", false)]
    [InlineData("guardian", "member", false)]
    [InlineData("", "member", false)]
    public void InvitePolicy_follows_the_role_table(string inviter, string invited, bool expected) =>
        Assert.Equal(expected, InvitePolicy.CanInvite(inviter, invited));

    // ----- InvitationRules
    private static readonly DateTimeOffset Expiry = new(2026, 1, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact] public void Invitation_before_expiry_is_usable() =>
        Assert.Equal(InvitationState.Usable, InvitationRules.Check(Expiry.AddSeconds(-1), Expiry, null));

    [Fact] public void Invitation_at_the_moment_of_expiry_is_expired() =>
        Assert.Equal(InvitationState.Expired, InvitationRules.Check(Expiry, Expiry, null));

    [Fact] public void Invitation_after_expiry_is_expired() =>
        Assert.Equal(InvitationState.Expired, InvitationRules.Check(Expiry.AddDays(1), Expiry, null));

    [Fact] public void Used_invitation_is_used_even_if_not_expired() =>
        Assert.Equal(InvitationState.Used, InvitationRules.Check(Expiry.AddDays(-1), Expiry, Expiry.AddDays(-2)));

    [Fact] public void Used_wins_over_expired() =>
        Assert.Equal(InvitationState.Used, InvitationRules.Check(Expiry.AddDays(5), Expiry, Expiry.AddDays(-2)));

    // ----- AgeRules
    [Theory]
    [InlineData("2008-06-15", "2026-06-14", true)]    // day before 18th birthday
    [InlineData("2008-06-15", "2026-06-15", false)]   // on the 18th birthday
    [InlineData("2008-06-15", "2026-06-16", false)]
    [InlineData("2000-01-01", "2026-01-01", false)]
    [InlineData("2015-03-10", "2026-01-01", true)]
    [InlineData("2008-12-31", "2026-12-30", true)]
    [InlineData("2008-12-31", "2026-12-31", false)]
    [InlineData("2008-02-29", "2026-02-28", true)]    // leap day: birthday counted on 1 March in non-leap years
    [InlineData("2008-02-29", "2026-03-01", false)]
    public void IsMinor_handles_birthdays_and_leap_days(string dob, string today, bool expected) =>
        Assert.Equal(expected, AgeRules.IsMinor(DateOnly.Parse(dob), DateOnly.Parse(today)));

    // ----- ClubSelection
    [Fact] public void No_clubs_means_no_club() =>
        Assert.Equal(ClubSelectionOutcome.NoClub, ClubSelection.Choose([], null).Outcome);

    [Fact] public void One_club_is_chosen_automatically()
    {
        var (outcome, id) = ClubSelection.Choose([7], null);
        Assert.Equal(ClubSelectionOutcome.Chosen, outcome);
        Assert.Equal(7, id);
    }

    [Fact] public void Several_clubs_require_a_choice() =>
        Assert.Equal(ClubSelectionOutcome.MustChoose, ClubSelection.Choose([1, 2], null).Outcome);

    [Fact] public void A_requested_club_must_be_one_of_the_users_clubs()
    {
        Assert.Equal(ClubSelectionOutcome.Chosen, ClubSelection.Choose([1, 2], 2).Outcome);
        Assert.Equal(ClubSelectionOutcome.NotAllowed, ClubSelection.Choose([1, 2], 3).Outcome);
        Assert.Equal(ClubSelectionOutcome.NotAllowed, ClubSelection.Choose([1], 99).Outcome);
    }

    // ----- InvitationTokens
    [Fact] public void Token_has_43_url_safe_characters()
    {
        var (token, _) = InvitationTokens.Generate();
        Assert.Equal(43, token.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", token);
    }

    [Fact] public void Hash_is_lowercase_hex_sha256_of_the_token()
    {
        var (token, hash) = InvitationTokens.Generate();
        Assert.Equal(64, hash.Length);
        Assert.Matches("^[0-9a-f]+$", hash);
        Assert.Equal(hash, InvitationTokens.Hash(token));
    }

    [Fact] public void Hash_matches_the_known_sha256_vector() =>
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", InvitationTokens.Hash("abc"));

    [Fact] public void Tokens_are_different_every_time()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => InvitationTokens.Generate().Token).ToHashSet();
        Assert.Equal(100, tokens.Count);
    }

    // ----- PasswordRules
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("123456789", false)]
    [InlineData("ten-chars!", true)]
    public void Password_minimum_length_is_10(string? password, bool ok) =>
        Assert.Equal(ok, PasswordRules.Validate(password) is null);

    [Fact] public void Password_maximum_length_is_128()
    {
        Assert.Null(PasswordRules.Validate(string.Concat(Enumerable.Repeat("tramvaj ", 16))));
        Assert.NotNull(PasswordRules.Validate(new string('a', 129)));
    }
}
