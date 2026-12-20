using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class ClubSettingsTextsTests
{
    private static ClubSettingsRequest Built(string? tz = "Europe/Zagreb", string? months = "12", string? membership = "7, 1", string? medical = "30, 7")
    {
        Assert.True(ClubSettingsTexts.TryBuild(tz, months, membership, medical, out var request, out var error));
        Assert.Null(error);
        return request!;
    }

    private static string Refused(string? tz = "Europe/Zagreb", string? months = "12", string? membership = "7, 1", string? medical = "30, 7")
    {
        Assert.False(ClubSettingsTexts.TryBuild(tz, months, membership, medical, out var request, out var error));
        Assert.Null(request);
        Assert.True(!string.IsNullOrEmpty(error));
        return error!;
    }

    [Fact]
    public void Days_are_read_from_commas_semicolons_or_spaces_largest_first_without_repeats()
    {
        Assert.True(ClubSettingsTexts.TryParseDays("1, 7,3 ;7  14", out var days, out var error));
        Assert.Null(error);
        Assert.Equal(new[] { 14, 7, 3, 1 }, days);

        Assert.True(ClubSettingsTexts.TryParseDays("0", out days, out _));
        Assert.Equal(new[] { 0 }, days);
        Assert.True(ClubSettingsTexts.TryParseDays("365", out days, out _));
        Assert.Equal(new[] { 365 }, days);
    }

    [Fact]
    public void Days_that_are_missing_not_numbers_or_out_of_range_are_refused_with_a_reason()
    {
        string? error;
        Assert.False(ClubSettingsTexts.TryParseDays("", out _, out error)); Assert.Contains("barem jedan", error);
        Assert.False(ClubSettingsTexts.TryParseDays(" , ; ", out _, out error)); Assert.Contains("barem jedan", error);
        Assert.False(ClubSettingsTexts.TryParseDays(null, out _, out error)); Assert.Contains("barem jedan", error);
        Assert.False(ClubSettingsTexts.TryParseDays("7, x", out _, out error)); Assert.Contains("brojevi", error);
        Assert.False(ClubSettingsTexts.TryParseDays("-1", out _, out error)); Assert.Contains("brojevi", error);
        Assert.False(ClubSettingsTexts.TryParseDays("7.5", out _, out error)); Assert.Contains("brojevi", error);
        Assert.False(ClubSettingsTexts.TryParseDays("366", out _, out error)); Assert.Contains("0 do 365", error);
        Assert.False(ClubSettingsTexts.TryParseDays("99999", out _, out error)); Assert.Contains("brojevi", error);
    }

    [Fact]
    public void At_most_ten_different_days_are_allowed_and_repeats_do_not_count()
    {
        Assert.True(ClubSettingsTexts.TryParseDays("1 2 3 4 5 6 7 8 9 10", out var days, out _));
        Assert.Equal(10, days.Length);
        Assert.False(ClubSettingsTexts.TryParseDays("1 2 3 4 5 6 7 8 9 10 11", out _, out var error));
        Assert.Contains("Najviše 10", error);
        Assert.True(ClubSettingsTexts.TryParseDays("7 7 7 7 7 7 7 7 7 7 7 7", out days, out _));
        Assert.Equal(new[] { 7 }, days);
    }

    [Fact]
    public void Days_are_shown_largest_first()
    {
        Assert.Equal("7, 1", ClubSettingsTexts.DaysText([1, 7]));
        Assert.Equal("30", ClubSettingsTexts.DaysText([30]));
        Assert.Equal("", ClubSettingsTexts.DaysText([]));
    }

    [Fact]
    public void A_good_form_becomes_a_request()
    {
        var request = Built(tz: "  Europe/London ", months: " 6 ", membership: "3, 14", medical: "60");

        Assert.Equal("Europe/London", request.Timezone);
        Assert.Equal(6, request.MedicalValidityMonths);
        Assert.Equal(new[] { 14, 3 }, request.MembershipReminderDays);
        Assert.Equal(new[] { 60 }, request.MedicalReminderDays);
    }

    [Fact]
    public void The_zone_the_months_and_both_day_lists_are_checked_and_the_message_says_which()
    {
        Assert.Contains("vremensku zonu", Refused(tz: ""));
        Assert.Contains("vremensku zonu", Refused(tz: "   "));
        Assert.Contains("vremensku zonu", Refused(tz: null));
        Assert.Contains("vremensku zonu", Refused(tz: new string('a', 65)));

        Assert.Contains("liječničkog pregleda je broj mjeseci", Refused(months: "0"));
        Assert.Contains("liječničkog pregleda je broj mjeseci", Refused(months: "61"));
        Assert.Contains("liječničkog pregleda je broj mjeseci", Refused(months: ""));
        Assert.Contains("liječničkog pregleda je broj mjeseci", Refused(months: "1,5"));
        Assert.Contains("liječničkog pregleda je broj mjeseci", Refused(months: "-3"));
        Assert.Equal(1, Built(months: "1").MedicalValidityMonths);
        Assert.Equal(60, Built(months: "60").MedicalValidityMonths);

        Assert.Contains("Podsjetnici za članarinu", Refused(membership: ""));
        Assert.Contains("Podsjetnici za članarinu", Refused(membership: "abc"));
        Assert.Contains("Podsjetnici za liječnički pregled", Refused(medical: ""));
        Assert.Contains("Podsjetnici za liječnički pregled", Refused(medical: "400"));
    }
}

public class StaffClubSettingsApiTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Authorization, string? Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(),
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static async Task<(ApiClient Client, Handler Handler)> MakeAsync(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var tokens = new InMemoryTokenStore();
        await tokens.SaveAsync(new Session("tok", DateTimeOffset.UtcNow.AddHours(1)));
        var handler = new Handler(respond);
        return (new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, tokens), handler);
    }

    private const string SettingsJson =
        "{\"timezone\":\"Europe/Zagreb\",\"currency\":\"EUR\",\"medicalValidityMonths\":12,\"membershipReminderDays\":[7,1],\"medicalReminderDays\":[30,7]}";

    [Fact]
    public async Task The_settings_are_read_from_the_club_settings_address()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, SettingsJson));

        var settings = await client.GetClubSettingsAsync();

        Assert.Equal(HttpMethod.Get, handler.Seen[0].Method);
        Assert.Equal("/api/club/settings", handler.Seen[0].Path);
        Assert.Equal("Bearer tok", handler.Seen[0].Authorization);
        Assert.Equal("Europe/Zagreb", settings.Timezone);
        Assert.Equal("EUR", settings.Currency);
        Assert.Equal(12, settings.MedicalValidityMonths);
        Assert.Equal(new[] { 7, 1 }, settings.MembershipReminderDays);
        Assert.Equal(new[] { 30, 7 }, settings.MedicalReminderDays);
    }

    [Fact]
    public async Task Saving_puts_the_four_values_and_no_currency()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, SettingsJson));

        await client.SaveClubSettingsAsync(new ClubSettingsRequest("Europe/Zagreb", 12, [7, 1], [30, 7]));

        var seen = handler.Seen[0];
        Assert.Equal(HttpMethod.Put, seen.Method);
        Assert.Equal("/api/club/settings", seen.Path);
        Assert.Contains("\"timezone\":\"Europe/Zagreb\"", seen.Body);
        Assert.Contains("\"medicalValidityMonths\":12", seen.Body);
        Assert.Contains("\"membershipReminderDays\":[7,1]", seen.Body);
        Assert.Contains("\"medicalReminderDays\":[30,7]", seen.Body);
        Assert.False(seen.Body!.Contains("currency"));
    }

    [Fact]
    public async Task The_servers_field_error_is_available_to_the_screen()
    {
        var (client, _) = await MakeAsync(_ => Json(HttpStatusCode.BadRequest,
            "{\"title\":\"Provjeri unos.\",\"errors\":{\"timezone\":[\"Nepoznata vremenska zona.\"]}}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            client.SaveClubSettingsAsync(new ClubSettingsRequest("Mars/Olympus", 12, [7], [30])));

        Assert.Equal("Nepoznata vremenska zona.", MemberRules.Describe(ex));
    }
}
