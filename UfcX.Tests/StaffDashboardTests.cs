using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class DashboardTextsTests
{
    [Theory]
    [InlineData(0, "0 članova")]
    [InlineData(1, "1 član")]
    [InlineData(2, "2 člana")]
    [InlineData(4, "4 člana")]
    [InlineData(5, "5 članova")]
    [InlineData(11, "11 članova")]
    [InlineData(12, "12 članova")]
    [InlineData(14, "14 članova")]
    [InlineData(21, "21 član")]
    [InlineData(22, "22 člana")]
    [InlineData(111, "111 članova")]
    public void Members_has_the_right_form(int count, string expected) => Assert.Equal(expected, DashboardTexts.Members(count));

    [Theory]
    [InlineData(1, "1 trening")]
    [InlineData(2, "2 treninga")]
    [InlineData(11, "11 treninga")]
    [InlineData(21, "21 trening")]
    public void Sessions_has_the_right_form(int count, string expected) => Assert.Equal(expected, DashboardTexts.Sessions(count));

    [Fact]
    public void The_month_label_has_a_trailing_dot()
    {
        Assert.Equal("12.2026.", DashboardTexts.MonthLabel(new DateOnly(2026, 12, 1)));
        Assert.Equal("01.2027.", DashboardTexts.MonthLabel(new DateOnly(2027, 1, 1)));
    }

    [Fact]
    public void Revenue_bars_are_scaled_to_the_biggest_month()
    {
        var bars = DashboardTexts.RevenueBars([new RevenueMonth(new DateOnly(2026, 11, 1), 50m), new RevenueMonth(new DateOnly(2026, 12, 1), 200m)], "EUR");
        Assert.Equal("11.2026.", bars[0].Label);
        Assert.Equal("50,00 EUR", bars[0].Value);
        Assert.Equal(0.25, bars[0].Progress);
        Assert.Equal(1.0, bars[1].Progress);
    }

    [Fact]
    public void Revenue_bars_of_a_club_without_income_are_empty_not_a_division_by_zero()
    {
        var bars = DashboardTexts.RevenueBars([new RevenueMonth(new DateOnly(2026, 12, 1), 0m)], "EUR");
        Assert.Equal(0.0, bars[0].Progress);
        Assert.Equal(0, DashboardTexts.RevenueBars([], "EUR").Count);
    }

    [Fact]
    public void Group_bars_show_the_average_and_are_scaled_to_the_busiest_group()
    {
        var bars = DashboardTexts.GroupBars([new GroupActivity(1, "Boks", 12, 8, 6.0), new GroupActivity(2, "Judo", 1, 2, 1.5), new GroupActivity(3, "Hrvanje", 4, 0, 0)]);
        Assert.Equal("Boks (12 članova)", bars[0].Label);
        Assert.Equal("6,0 po treningu (8 treninga)", bars[0].Value);
        Assert.Equal(1.0, bars[0].Progress);
        Assert.Equal("Judo (1 član)", bars[1].Label);
        Assert.Equal("1,5 po treningu (2 treninga)", bars[1].Value);
        Assert.Equal(0.25, bars[1].Progress);
        Assert.Equal("nema podataka", bars[2].Value);
        Assert.Equal(0.0, bars[2].Progress);
    }

    [Fact]
    public void An_inactive_member_shows_the_last_visit_or_that_there_was_none()
    {
        Assert.Equal("zadnji dolazak 01.10.2026.", DashboardTexts.InactiveLine(new InactiveMember(1, "A", "Boks", new DateOnly(2026, 10, 1))));
        Assert.Equal("nema evidentiranih dolazaka", DashboardTexts.InactiveLine(new InactiveMember(1, "A", "Boks", null)));
    }

    [Fact]
    public void Fee_problems_are_late_plus_never_paid()
    {
        var s = new DashboardSummary(10, 1, 3, 4, null, "EUR", null, [], []);
        Assert.Equal(7, DashboardTexts.FeeProblems(s));
    }
}

public class StaffDashboardApiTests
{
    private sealed class Handler(string json) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Urls.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private static ApiClient Client(Handler handler)
    {
        var store = new InMemoryTokenStore();
        store.SaveAsync(new Session("t", DateTimeOffset.UtcNow.AddHours(1))).GetAwaiter().GetResult();
        return new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://server.invalid/") }, store);
    }

    [Fact]
    public async Task The_whole_summary_is_read_in_one_call()
    {
        var handler = new Handler("""
            {"activeMembers":12,"newThisMonth":2,"feesOverdue":3,"feesNoPayment":1,"revenueThisMonth":110.0,"currency":"EUR",
             "revenueByMonth":[{"month":"2026-11-01","amount":50.0},{"month":"2026-12-01","amount":110.0}],
             "groups":[{"groupId":7,"name":"Boks","membersCount":9,"sessions":4,"averagePresent":5.5}],
             "inactive":[{"memberId":3,"fullName":"Ana Anić","groups":"Boks, Judo","lastSeen":null}]}
            """);
        var summary = await Client(handler).GetDashboardAsync();

        Assert.Equal("/api/dashboard", handler.Urls[0]);
        Assert.Equal(12, summary.ActiveMembers);
        Assert.Equal(110m, summary.RevenueThisMonth);
        Assert.Equal(new DateOnly(2026, 12, 1), summary.RevenueByMonth![1].Month);
        Assert.Equal(5.5, summary.Groups[0].AveragePresent);
        Assert.Null(summary.Inactive[0].LastSeen);
    }

    [Fact]
    public async Task A_trainers_summary_has_no_revenue()
    {
        var handler = new Handler("""
            {"activeMembers":3,"newThisMonth":0,"feesOverdue":0,"feesNoPayment":0,"revenueThisMonth":null,"currency":"EUR",
             "revenueByMonth":null,"groups":[],"inactive":[]}
            """);
        var summary = await Client(handler).GetDashboardAsync();

        Assert.Null(summary.RevenueThisMonth);
        Assert.Null(summary.RevenueByMonth);
    }
}
