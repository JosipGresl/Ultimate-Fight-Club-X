using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class FeePlanTextsTests
{
    private static readonly DateOnly Today = new(2026, 12, 20);
    private static readonly DateOnly From = new(2026, 1, 1);

    private static FeePlanForm Form(string? name = "Jedan sport", string? min = "1", string? max = "1", string? amount = "50",
        string? months = "1", DateOnly? from = null, DateOnly? until = null) =>
        new(name, min, max, amount, months, from ?? From, until);

    private static FeePlanRequest Built(FeePlanForm form)
    {
        Assert.True(FeePlanTexts.TryBuild(form, out var request, out var error));
        Assert.Null(error);
        return request!;
    }

    private static string Refused(FeePlanForm form)
    {
        Assert.False(FeePlanTexts.TryBuild(form, out var request, out var error));
        Assert.Null(request);
        Assert.True(!string.IsNullOrEmpty(error));
        return error!;
    }

    [Fact]
    public void A_good_form_becomes_a_request_with_the_typed_values_tidied_up()
    {
        var request = Built(Form(name: "  Dva sporta ", min: " 2 ", max: " ", amount: " 60,5 ", months: "3", until: new DateOnly(2027, 6, 30)));

        Assert.Equal("Dva sporta", request.Name);
        Assert.Equal(2, request.MinSports);
        Assert.Null(request.MaxSports);
        Assert.Equal(60.5m, request.Amount);
        Assert.Equal(3, request.PeriodMonths);
        Assert.Equal(From, request.ValidFrom);
        Assert.Equal(new DateOnly(2027, 6, 30), request.ValidUntil);
    }

    [Fact]
    public void An_empty_maximum_means_no_upper_limit_and_a_typed_one_is_kept()
    {
        Assert.Null(Built(Form(min: "2", max: "")).MaxSports);
        Assert.Null(Built(Form(min: "2", max: null)).MaxSports);
        Assert.Equal(3, Built(Form(min: "2", max: "3")).MaxSports);
        Assert.Equal(2, Built(Form(min: "2", max: "2")).MaxSports);
    }

    [Fact]
    public void Amounts_accept_a_comma_or_a_point_and_two_decimals_only()
    {
        decimal amount;
        Assert.True(FeePlanTexts.TryParseAmount("50", out amount)); Assert.Equal(50m, amount);
        Assert.True(FeePlanTexts.TryParseAmount("50,00", out amount)); Assert.Equal(50m, amount);
        Assert.True(FeePlanTexts.TryParseAmount("49.99", out amount)); Assert.Equal(49.99m, amount);
        Assert.True(FeePlanTexts.TryParseAmount(" 0,5 ", out amount)); Assert.Equal(0.5m, amount);
        Assert.True(FeePlanTexts.TryParseAmount("10000", out amount)); Assert.Equal(10000m, amount);

        foreach (var bad in new[] { "", "  ", "abc", "-5", "+5", "5 0", "1.000,00", "50,001", "50.", ".5", "5,5,5", "100000", "5e2" })
            Assert.False(FeePlanTexts.TryParseAmount(bad, out _));
        Assert.False(FeePlanTexts.TryParseAmount(null, out _));
    }

    [Fact]
    public void The_amount_must_be_above_zero_and_at_most_ten_thousand()
    {
        Assert.Contains("Iznos", Refused(Form(amount: "0")));
        Assert.Contains("Iznos", Refused(Form(amount: "0,00")));
        Assert.Contains("Iznos", Refused(Form(amount: "10000,01")));
        Assert.Contains("iznos", Refused(Form(amount: "")));
        Assert.Equal(10000m, Built(Form(amount: "10000")).Amount);
        Assert.Equal(0.01m, Built(Form(amount: "0,01")).Amount);
    }

    [Fact]
    public void The_name_is_required_and_at_most_120_characters()
    {
        Assert.Contains("Naziv", Refused(Form(name: "")));
        Assert.Contains("Naziv", Refused(Form(name: "   ")));
        Assert.Contains("Naziv", Refused(Form(name: null)));
        Assert.Contains("Naziv", Refused(Form(name: new string('x', 121))));
        Assert.Equal(120, Built(Form(name: new string('x', 120))).Name.Length);
    }

    [Fact]
    public void The_number_of_sports_is_checked()
    {
        Assert.Contains("Najmanje", Refused(Form(min: "0")));
        Assert.Contains("Najmanje", Refused(Form(min: "")));
        Assert.Contains("Najmanje", Refused(Form(min: "x")));
        Assert.Contains("Najmanje", Refused(Form(min: "-1")));
        Assert.Contains("Najmanje", Refused(Form(min: "101", max: "")));
        Assert.Contains("Najviše", Refused(Form(min: "3", max: "2")));
        Assert.Contains("Najviše", Refused(Form(min: "1", max: "abc")));
        Assert.Contains("Najviše", Refused(Form(min: "1", max: "101")));
        Assert.Equal(100, Built(Form(min: "100", max: "100")).MinSports);
    }

    [Fact]
    public void The_length_is_one_to_24_months()
    {
        Assert.Equal(1, Built(Form(months: "1")).PeriodMonths);
        Assert.Equal(24, Built(Form(months: "24")).PeriodMonths);
        Assert.Contains("Trajanje", Refused(Form(months: "0")));
        Assert.Contains("Trajanje", Refused(Form(months: "25")));
        Assert.Contains("Trajanje", Refused(Form(months: "")));
        Assert.Contains("Trajanje", Refused(Form(months: "1,5")));
    }

    [Fact]
    public void The_end_may_be_the_start_day_but_not_before_it()
    {
        Assert.Equal(From, Built(Form(until: From)).ValidUntil);
        Assert.Contains("Kraj", Refused(Form(until: From.AddDays(-1))));
    }

    [Fact]
    public void Counts_use_the_right_croatian_word()
    {
        Assert.Equal("1 sport", FeePlanTexts.SportsText(1, 1));
        Assert.Equal("2 sporta", FeePlanTexts.SportsText(2, 2));
        Assert.Equal("5 sportova", FeePlanTexts.SportsText(5, 5));
        Assert.Equal("1–3 sportova", FeePlanTexts.SportsText(1, 3));
        Assert.Equal("2 ili više sportova", FeePlanTexts.SportsText(2, null));
        Assert.Equal("11 sportova", FeePlanTexts.SportsText(11, 11));
        Assert.Equal("21 sport", FeePlanTexts.SportsText(21, 21));

        Assert.Equal("1 mjesec", FeePlanTexts.PeriodText(1));
        Assert.Equal("3 mjeseca", FeePlanTexts.PeriodText(3));
        Assert.Equal("12 mjeseci", FeePlanTexts.PeriodText(12));
        Assert.Equal("24 mjeseca", FeePlanTexts.PeriodText(24));
        Assert.Equal("6 mjeseci", FeePlanTexts.PeriodText(6));
    }

    private static FeePlanSummary Plan(long id = 1, int min = 1, DateOnly? from = null, DateOnly? until = null, decimal amount = 50m) =>
        new(id, "Plan", min, min, amount, "EUR", 1, from ?? From, until);

    [Fact]
    public void The_price_line_shows_the_amount_the_currency_and_the_length()
    {
        Assert.Equal("50,00 EUR za 1 mjesec", FeePlanTexts.Price(Plan()));
        Assert.Equal("60,50 EUR za 3 mjeseca", FeePlanTexts.Price(Plan(amount: 60.5m) with { PeriodMonths = 3 }));
    }

    [Fact]
    public void The_validity_says_whether_a_plan_is_running_not_started_or_ended()
    {
        Assert.Equal("Vrijedi od 01.01.2026.", FeePlanTexts.ValidityText(Plan(), Today));
        Assert.Equal("Vrijedi od 01.01.2026. do 31.12.2026.", FeePlanTexts.ValidityText(Plan(until: new DateOnly(2026, 12, 31)), Today));
        Assert.Equal("Vrijedi od 01.01.2026. do 20.12.2026.", FeePlanTexts.ValidityText(Plan(until: Today), Today));
        Assert.Equal("Završio 19.12.2026.", FeePlanTexts.ValidityText(Plan(until: Today.AddDays(-1)), Today));
        Assert.Equal("Počinje 01.01.2027.", FeePlanTexts.ValidityText(Plan(from: new DateOnly(2027, 1, 1)), Today));
        Assert.Equal("Počinje 01.01.2027., do 31.12.2027.",
            FeePlanTexts.ValidityText(Plan(from: new DateOnly(2027, 1, 1), until: new DateOnly(2027, 12, 31)), Today));
        Assert.False(FeePlanTexts.IsEnded(Plan(until: Today), Today));
        Assert.True(FeePlanTexts.IsEnded(Plan(until: Today.AddDays(-1)), Today));
        Assert.False(FeePlanTexts.IsEnded(Plan(), Today));
    }

    [Fact]
    public void Plans_in_force_come_first_by_sports_and_ended_plans_last()
    {
        var ended = Plan(id: 1, min: 1, until: Today.AddDays(-1));
        var two = Plan(id: 2, min: 2);
        var oneLater = Plan(id: 3, min: 1, from: new DateOnly(2027, 1, 1));
        var one = Plan(id: 4, min: 1);

        var sorted = FeePlanTexts.Sort([two, ended, oneLater, one], Today);

        Assert.Equal(new long[] { 4, 3, 2, 1 }, sorted.Select(p => p.Id).ToArray());
    }
}

public class StaffFeePlansApiTests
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

    private const string PlanJson =
        "{\"id\":7,\"name\":\"Plan\",\"minSports\":1,\"maxSports\":null,\"amount\":55.5,\"currency\":\"EUR\",\"periodMonths\":3," +
        "\"validFrom\":\"2026-01-01\",\"validUntil\":null}";

    [Fact]
    public async Task The_list_asks_for_current_plans_by_default_and_for_ended_ones_when_told()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, "[" + PlanJson + "]"));

        var current = await client.GetFeePlansAsync();
        var all = await client.GetFeePlansAsync(includeEnded: true);

        Assert.Equal("/api/fee-plans?includeEnded=false", handler.Seen[0].Path);
        Assert.Equal("/api/fee-plans?includeEnded=true", handler.Seen[1].Path);
        Assert.Equal("Bearer tok", handler.Seen[0].Authorization);
        Assert.Equal(55.5m, current[0].Amount);
        Assert.Null(current[0].MaxSports);
        Assert.Equal(new DateOnly(2026, 1, 1), all[0].ValidFrom);
        Assert.Null(all[0].ValidUntil);
    }

    [Fact]
    public async Task A_new_plan_is_posted_with_all_its_fields()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.Created, PlanJson));

        var created = await client.CreateFeePlanAsync(new FeePlanRequest("Plan", 1, null, 55.5m, new DateOnly(2026, 1, 1), null, 3));

        var seen = handler.Seen[0];
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal("/api/fee-plans", seen.Path);
        Assert.Contains("\"name\":\"Plan\"", seen.Body);
        Assert.Contains("\"minSports\":1", seen.Body);
        Assert.Contains("\"maxSports\":null", seen.Body);
        Assert.Contains("\"amount\":55.5", seen.Body);
        Assert.Contains("\"validFrom\":\"2026-01-01\"", seen.Body);
        Assert.Contains("\"periodMonths\":3", seen.Body);
        Assert.Equal(7L, created.Id);
    }

    [Fact]
    public async Task A_changed_plan_is_put_to_its_own_address()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, PlanJson));

        var changed = await client.UpdateFeePlanAsync(7, new FeePlanRequest("Plan", 1, 2, 55.5m, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 3));

        var seen = handler.Seen[0];
        Assert.Equal(HttpMethod.Put, seen.Method);
        Assert.Equal("/api/fee-plans/7", seen.Path);
        Assert.Contains("\"maxSports\":2", seen.Body);
        Assert.Contains("\"validUntil\":\"2026-12-31\"", seen.Body);
        Assert.Equal(3, changed.PeriodMonths);
    }

    [Fact]
    public async Task The_servers_refusal_is_shown_as_it_is()
    {
        var (client, _) = await MakeAsync(_ => Json(HttpStatusCode.Conflict,
            "{\"title\":\"Postoji cjenik za isti broj sportova koji se preklapa u vremenu.\"}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            client.UpdateFeePlanAsync(7, new FeePlanRequest("Plan", 1, 2, 55.5m, new DateOnly(2026, 1, 1), null, 3)));

        Assert.Equal("Postoji cjenik za isti broj sportova koji se preklapa u vremenu.", ex.Message);
    }
}
