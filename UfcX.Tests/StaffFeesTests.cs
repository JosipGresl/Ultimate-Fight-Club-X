using System.Net;
using System.Text;
using System.Text.Json;
using UfcX.Client;

namespace UfcX.Tests;

public class FeeTextsTests
{
    private static readonly DateOnly D = new(2026, 12, 31);

    private static MembershipRow R(long id, string name, string standing, PeriodInfo? pending = null) =>
        new(id, name, standing, standing == FeeTexts.None ? null : D, null, pending);

    private static PeriodInfo P(decimal? amount = 50m) =>
        new(1, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), "Pending", 1, amount, amount is null ? null : "EUR");

    [Fact]
    public void Each_standing_has_its_text_and_tone()
    {
        Assert.Equal(new Display("Nema evidentirane uplate", Tone.Bad), FeeTexts.Standing("None", null, null));
        Assert.Equal(new Display("Kasni (vrijedilo do 31.12.2026.)", Tone.Bad), FeeTexts.Standing("Expired", D, -3));
        Assert.Equal(new Display("Dospijeva 31.12.2026. (još 3 dana)", Tone.Warning), FeeTexts.Standing("ExpiringSoon", D, 3));
        Assert.Equal(new Display("Plaćeno do 31.12.2026.", Tone.Good), FeeTexts.Standing("Active", D, 40));
    }

    [Fact]
    public void Expiring_today_says_so_without_a_count_of_zero_days()
    {
        Assert.Equal("Dospijeva 31.12.2026. (još 0 dana)", FeeTexts.Standing("ExpiringSoon", D, 0).Text);
    }

    [Fact]
    public void A_negative_count_of_days_is_never_shown()
    {
        Assert.Equal("Dospijeva 31.12.2026.", FeeTexts.Standing("ExpiringSoon", D, -1).Text);
        Assert.Equal("Dospijeva 31.12.2026.", FeeTexts.Standing("ExpiringSoon", D, null).Text);
    }

    [Fact]
    public void An_unknown_standing_does_not_crash()
    {
        Assert.Equal(Tone.Neutral, FeeTexts.Standing("Whatever", D, 1).Tone);
        Assert.Equal(Tone.Neutral, FeeTexts.Standing("Active", null, null).Tone);
    }

    [Fact]
    public void A_pending_period_shows_the_amount_only_when_it_is_known()
    {
        Assert.Equal("", FeeTexts.PendingText(null));
        Assert.Equal("Čeka uplatu: 50,00 EUR za 01.01.2027. – 31.01.2027.", FeeTexts.PendingText(P(50m)));
        Assert.Equal("Čeka uplatu za 01.01.2027. – 31.01.2027.", FeeTexts.PendingText(P(null)));
    }

    [Fact]
    public void The_list_puts_the_late_first_and_sorts_by_name_inside_a_group()
    {
        var rows = new List<MembershipRow>
        {
            R(1, "Zoran", "Active"), R(2, "Ana", "None"), R(3, "ivo", "Expired"),
            R(4, "Boris", "ExpiringSoon"), R(5, "Ante", "Expired"), R(6, "Ana", "Active")
        };
        var ids = FeeTexts.Filter(rows, onlyProblems: false).Select(r => r.MemberId).ToList();
        Assert.Equal([5L, 3L, 2L, 4L, 6L, 1L], ids);
    }

    [Fact]
    public void Only_problems_keeps_the_late_and_those_without_a_payment()
    {
        var rows = new List<MembershipRow> { R(1, "A", "Active"), R(2, "B", "None"), R(3, "C", "Expired"), R(4, "D", "ExpiringSoon") };
        Assert.Equal([3L, 2L], FeeTexts.Filter(rows, onlyProblems: true).Select(r => r.MemberId).ToList());
    }

    [Fact]
    public void The_summary_counts_each_kind()
    {
        var rows = new List<MembershipRow> { R(1, "A", "Active"), R(2, "B", "None"), R(3, "C", "Expired"), R(4, "D", "Expired"), R(5, "E", "ExpiringSoon"), R(6, "F", "ExpiringSoon"), R(7, "G", "ExpiringSoon"), R(8, "H", "Active") };
        Assert.Equal("Kasne: 2 · Bez uplate: 1 · Dospijevaju uskoro: 3", FeeTexts.Summary(rows));
    }

    [Fact]
    public void The_cash_confirmation_names_the_amount_and_the_member()
    {
        Assert.Equal("Evidentirati gotovinsku uplatu od 50,00 EUR za Ana Anić (01.01.2027. – 31.01.2027.)?", FeeTexts.CashConfirm("Ana Anić", P(50m)));
        Assert.Equal("Evidentirati gotovinsku uplatu za Ana Anić?", FeeTexts.CashConfirm("Ana Anić", P(null)));
    }
}

public class StaffFeesApiTests
{
    private sealed class Handler(string json) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method, request.RequestUri!.PathAndQuery, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static ApiClient Client(Handler handler)
    {
        var store = new InMemoryTokenStore();
        store.SaveAsync(new Session("t", DateTimeOffset.UtcNow.AddHours(1))).GetAwaiter().GetResult();
        return new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://server.invalid/") }, store);
    }

    private const string PeriodJson =
        """{"id":7,"validFrom":"2027-01-01","validUntil":"2027-01-31","status":"Pending","sportsCount":1,"amountDue":50.0,"currency":"EUR"}""";

    [Fact]
    public async Task The_overview_is_read_in_one_call()
    {
        var handler = new Handler(
            "[{\"memberId\":1,\"fullName\":\"Ana Anić\",\"standing\":\"Active\",\"paidUntil\":\"2026-12-31\",\"daysLeft\":15,\"pending\":" + PeriodJson + "},"
            + "{\"memberId\":2,\"fullName\":\"Ivo Ivić\",\"standing\":\"None\",\"paidUntil\":null,\"daysLeft\":null,\"pending\":null}]");
        var rows = await Client(handler).GetMembershipsAsync();

        Assert.Equal("/api/memberships", handler.Calls[0].Url);
        Assert.Equal(2, rows.Count);
        Assert.Equal(new DateOnly(2026, 12, 31), rows[0].PaidUntil);
        Assert.Equal(50m, rows[0].Pending!.AmountDue);
        Assert.Null(rows[1].Pending);
    }

    [Fact]
    public async Task One_membership_is_read_by_member()
    {
        var handler = new Handler("""{"memberId":4,"standing":"Expired","paidUntil":"2026-10-01","daysLeft":-75,"pending":null}""");
        var status = await Client(handler).GetMembershipAsync(4);

        Assert.Equal("/api/members/4/membership", handler.Calls[0].Url);
        Assert.Equal("Expired", status.Standing);
        Assert.Equal(-75, status.DaysLeft);
    }

    [Fact]
    public async Task A_period_is_issued_with_a_post_without_a_body()
    {
        var handler = new Handler(PeriodJson);
        var period = await Client(handler).CreatePeriodAsync(4);

        Assert.Equal(HttpMethod.Post, handler.Calls[0].Method);
        Assert.Equal("/api/members/4/membership-periods", handler.Calls[0].Url);
        Assert.Null(handler.Calls[0].Body);
        Assert.Equal(7, period.Id);
    }

    [Fact]
    public async Task Cash_is_recorded_for_the_period()
    {
        var handler = new Handler(PeriodJson.Replace("Pending", "Paid"));
        var period = await Client(handler).PayCashAsync(7);

        Assert.Equal(HttpMethod.Post, handler.Calls[0].Method);
        Assert.Equal("/api/membership-periods/7/cash-payment", handler.Calls[0].Url);
        Assert.Equal("Paid", period.Status);
    }
}
