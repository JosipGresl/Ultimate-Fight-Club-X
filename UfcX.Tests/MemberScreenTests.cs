using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class ProfileTextsTests
{
    private static readonly DateOnly D = new(2026, 6, 15);

    [Theory]
    [InlineData(1, "1 dan")]
    [InlineData(2, "2 dana")]
    [InlineData(4, "4 dana")]
    [InlineData(5, "5 dana")]
    [InlineData(11, "11 dana")]
    [InlineData(12, "12 dana")]
    [InlineData(21, "21 dan")]
    [InlineData(101, "101 dan")]
    [InlineData(111, "111 dana")]
    [InlineData(30, "30 dana")]
    public void Days_follow_the_croatian_plural(int n, string expected) => Assert.Equal(expected, ProfileTexts.Days(n));

    [Fact]
    public void Dates_are_written_day_month_year_with_a_final_dot() =>
        Assert.Equal("05.01.2027.", ProfileTexts.Date(new DateOnly(2027, 1, 5)));

    [Fact]
    public void A_one_day_competition_shows_one_date_and_a_longer_one_a_range()
    {
        Assert.Equal("12.07.2026.", ProfileTexts.DateRange(new DateOnly(2026, 7, 12), null));
        Assert.Equal("12.07.2026.", ProfileTexts.DateRange(new DateOnly(2026, 7, 12), new DateOnly(2026, 7, 12)));
        Assert.Equal("12.07.2026. – 13.07.2026.", ProfileTexts.DateRange(new DateOnly(2026, 7, 12), new DateOnly(2026, 7, 13)));
    }

    [Theory]
    [InlineData(50, "50,00 EUR")]
    [InlineData(60.5, "60,50 EUR")]
    [InlineData(0.05, "0,05 EUR")]
    public void Money_uses_a_decimal_comma(double amount, string expected) =>
        Assert.Equal(expected, ProfileTexts.Money((decimal)amount, "EUR"));

    [Fact]
    public void An_active_membership_is_good_and_says_until_when()
    {
        var d = ProfileTexts.Membership(new MeMembership("Active", D, 20, null, null));
        Assert.Equal("Članarina vrijedi do 15.06.2026. (još 20 dana).", d.Text);
        Assert.Equal(Tone.Good, d.Tone);
    }

    [Fact]
    public void A_membership_running_out_is_a_warning_with_the_amount_to_pay()
    {
        var d = ProfileTexts.Membership(new MeMembership("ExpiringSoon", D, 5, 50m, "EUR"));
        Assert.Equal("Članarina ističe 15.06.2026. (još 5 dana). Za platiti: 50,00 EUR.", d.Text);
        Assert.Equal(Tone.Warning, d.Tone);
    }

    [Fact]
    public void A_sentence_ending_in_a_date_has_one_dot_not_two()
    {
        Assert.Equal("Članarina vrijedi do 15.06.2026.", ProfileTexts.Membership(new MeMembership("Active", D, null, null, null)).Text);
        Assert.Equal("Liječnički pregled ističe 15.06.2026.", ProfileTexts.Medical(new MeMedical("ExpiringSoon", D, null)).Text);
    }

    [Fact]
    public void A_membership_that_ends_today_says_so()
    {
        var d = ProfileTexts.Membership(new MeMembership("ExpiringSoon", D, 0, null, null));
        Assert.Equal("Članarina ističe 15.06.2026. (još samo danas).", d.Text);
    }

    [Fact]
    public void An_expired_membership_is_bad()
    {
        var d = ProfileTexts.Membership(new MeMembership("Expired", D, null, 60m, "EUR"));
        Assert.Equal("Članarina je istekla 15.06.2026. Za platiti: 60,00 EUR.", d.Text);
        Assert.Equal(Tone.Bad, d.Tone);
    }

    [Fact]
    public void A_membership_never_paid_is_a_warning()
    {
        var d = ProfileTexts.Membership(new MeMembership("None", null, null, null, null));
        Assert.Equal("Članarina još nije plaćena.", d.Text);
        Assert.Equal(Tone.Warning, d.Tone);
    }

    [Theory]
    [InlineData("Active", true)]
    [InlineData("Surprise", false)]
    public void A_standing_the_app_does_not_know_never_crashes(string standing, bool hasDate)
    {
        var d = ProfileTexts.Membership(new MeMembership(standing, hasDate ? D : null, null, null, null));
        Assert.True(d.Text.Length > 0);
    }

    [Fact]
    public void A_standing_without_its_date_is_unknown_rather_than_wrong()
    {
        // The server says Active but sends no date: the app must not invent one.
        Assert.Equal(Tone.Neutral, ProfileTexts.Membership(new MeMembership("Active", null, null, null, null)).Tone);
        Assert.Equal(Tone.Neutral, ProfileTexts.Medical(new MeMedical("Expired", null, null)).Tone);
    }

    [Fact]
    public void Medical_exam_lines_use_the_right_verb_for_the_exam()
    {
        Assert.Equal("Liječnički pregled vrijedi do 15.06.2026. (još 200 dana).", ProfileTexts.Medical(new MeMedical("Active", D, 200)).Text);
        Assert.Equal("Liječnički pregled ističe 15.06.2026. (još 1 dan).", ProfileTexts.Medical(new MeMedical("ExpiringSoon", D, 1)).Text);
        Assert.Equal("Liječnički pregled je istekao 15.06.2026.", ProfileTexts.Medical(new MeMedical("Expired", D, null)).Text);
        Assert.Equal("Liječnički pregled nije evidentiran.", ProfileTexts.Medical(new MeMedical("None", null, null)).Text);
        Assert.Equal(Tone.Bad, ProfileTexts.Medical(new MeMedical("Expired", D, null)).Tone);
    }

    [Fact]
    public void A_missing_consent_is_a_warning_and_a_given_one_is_good()
    {
        Assert.Equal(Tone.Warning, ProfileTexts.Consent(new MeConsent("member", false)).Tone);
        Assert.Equal(Tone.Good, ProfileTexts.Consent(new MeConsent("member", true)).Tone);
    }

    [Theory]
    [InlineData("RegistrationOpen", "Prijave otvorene")]
    [InlineData("RegistrationClosed", "Prijave zatvorene")]
    [InlineData("InProgress", "U tijeku")]
    [InlineData("Finished", "Završeno")]
    [InlineData("Whatever", "")]
    public void Competition_phases_have_a_text(string phase, string expected) =>
        Assert.Equal(expected, ProfileTexts.CompetitionPhase(phase));

    [Theory]
    [InlineData("registered", "Prijavljen/a")]
    [InlineData("withdrawn", "Odustao/la")]
    [InlineData("competed", "Nastupio/la")]
    [InlineData("other", "")]
    public void Entry_statuses_have_a_text(string status, string expected) =>
        Assert.Equal(expected, ProfileTexts.EntryStatus(status));

    [Fact]
    public void A_result_joins_what_is_there_and_skips_what_is_not()
    {
        Assert.Equal("-80 kg · 2. mjesto · Izgubljeno finale", ProfileTexts.Result("-80 kg", 2, "Izgubljeno finale"));
        Assert.Equal("1. mjesto", ProfileTexts.Result(null, 1, null));
        Assert.Equal("-80 kg", ProfileTexts.Result(" -80 kg ", null, "  "));
        Assert.Equal("", ProfileTexts.Result(null, null, null));
    }
}

public class SafeLinkTests
{
    [Theory]
    [InlineData("https://smoothcomp.com/en/event/123")]
    [InlineData("  https://smoothcomp.com/en/event/123  ")]
    public void A_plain_https_address_is_allowed(string url)
    {
        Assert.True(SafeLink.TryGet(url, out var uri));
        Assert.Equal("https", uri!.Scheme);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://smoothcomp.com/event")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("intent://scan/#Intent;scheme=zxing;end")]
    [InlineData("smoothcomp.com/event")]
    [InlineData("https://user:pw@smoothcomp.com/event")]
    [InlineData("https://")]
    public void Anything_else_is_not_opened(string? url)
    {
        Assert.False(SafeLink.TryGet(url, out var uri));
        Assert.Null(uri);
    }

    [Fact]
    public void A_very_long_address_is_not_opened() =>
        Assert.False(SafeLink.TryGet("https://example.com/" + new string('a', SafeLink.MaxLength), out _));
}

public class MemberApiTests
{
    private sealed class Handler(string body) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private static async Task<(ApiClient Client, Handler Handler)> SignedInAsync(string body)
    {
        var tokens = new InMemoryTokenStore();
        await tokens.SaveAsync(new Session("tok", DateTimeOffset.UtcNow.AddHours(1)));
        var handler = new Handler(body);
        return (new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, tokens), handler);
    }

    [Fact]
    public async Task Competitions_are_read_from_the_list_route()
    {
        var (client, handler) = await SignedInAsync("""
            [{"id":4,"name":"Državno prvenstvo","location":"Zagreb","startsOn":"2026-07-12","endsOn":null,"registrationDeadline":"2026-07-01",
              "description":null,"externalUrl":"https://smoothcomp.com/en/event/4","sportId":null,"isPublished":true,"phase":"RegistrationOpen"}]
            """);

        var list = await client.GetCompetitionsAsync();

        Assert.Equal("/api/competitions", handler.Paths[0]);
        Assert.Equal("Državno prvenstvo", list[0].Name);
        Assert.Equal(new DateOnly(2026, 7, 12), list[0].StartsOn);
        Assert.Null(list[0].EndsOn);
        Assert.Equal("RegistrationOpen", list[0].Phase);
    }

    [Fact]
    public async Task A_members_history_is_read_from_the_members_route()
    {
        var (client, handler) = await SignedInAsync("""
            [{"competitionId":4,"name":"Državno prvenstvo","startsOn":"2026-07-12","status":"competed","category":"-80 kg","placement":2,"resultNote":null}]
            """);

        var list = await client.GetMemberCompetitionsAsync(11);

        Assert.Equal("/api/members/11/competitions", handler.Paths[0]);
        Assert.Equal((short)2, list[0].Placement);
        Assert.Equal("competed", list[0].Status);
    }
}
