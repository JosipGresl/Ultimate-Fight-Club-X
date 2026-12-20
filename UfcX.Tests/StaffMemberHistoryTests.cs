using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class MemberHistoryTextsTests
{
    private static MemberAttendanceItem Item(string status, long group = 1, int day = 15) =>
        new(1, group, new DateTimeOffset(2026, 12, day, 17, 0, 0, TimeSpan.Zero), status);

    [Fact]
    public void Only_an_admin_can_bring_back_a_member_who_has_left()
    {
        Assert.True(MemberHistoryTexts.CanRejoin(true, new DateOnly(2026, 1, 5)));
        Assert.False(MemberHistoryTexts.CanRejoin(true, null));
        Assert.False(MemberHistoryTexts.CanRejoin(false, new DateOnly(2026, 1, 5)));
        Assert.False(MemberHistoryTexts.CanRejoin(false, null));
    }

    [Fact]
    public void The_confirmation_names_the_member_and_says_what_is_not_restored()
    {
        var text = MemberHistoryTexts.RejoinConfirm("Ana Horvat");

        Assert.Contains("Ana Horvat", text);
        Assert.Contains("Grupe", text);
        Assert.Contains("članarinu", text);
    }

    [Fact]
    public void The_time_is_shown_in_the_clubs_zone_with_the_weekday()
    {
        var zagreb = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zagreb");
        var utc = TimeZoneInfo.Utc;
        var start = new DateTimeOffset(2026, 12, 15, 17, 0, 0, TimeSpan.Zero);   // a Tuesday

        Assert.Equal("uto 15.12.2026. 18:00", MemberHistoryTexts.When(start, zagreb));
        Assert.Equal("uto 15.12.2026. 17:00", MemberHistoryTexts.When(start, utc));
        // 23:30 UTC is already the next day in Zagreb
        Assert.Equal("sri 16.12.2026. 00:30", MemberHistoryTexts.When(new DateTimeOffset(2026, 12, 15, 23, 30, 0, TimeSpan.Zero), zagreb));
        Assert.Equal("ned 20.12.2026. 09:00", MemberHistoryTexts.When(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero), utc));
    }

    [Fact]
    public void A_group_that_the_account_cannot_name_is_shown_as_another_group()
    {
        var names = new Dictionary<long, string> { [1] = "Boks početnici" };

        Assert.Equal("Boks početnici", MemberHistoryTexts.GroupName(1, names));
        Assert.Equal("Druga grupa", MemberHistoryTexts.GroupName(2, names));
    }

    [Fact]
    public void Each_status_has_its_colour()
    {
        Assert.Equal(Tone.Good, MemberHistoryTexts.StatusTone("present"));
        Assert.Equal(Tone.Bad, MemberHistoryTexts.StatusTone("absent"));
        Assert.Equal(Tone.Warning, MemberHistoryTexts.StatusTone("excused"));
        Assert.Equal(Tone.Neutral, MemberHistoryTexts.StatusTone("something-new"));
    }

    [Fact]
    public void The_summary_counts_each_status_and_says_so_when_nothing_is_recorded()
    {
        Assert.Equal("Još nema evidentiranih dolazaka.", MemberHistoryTexts.Summary([]));
        var items = new List<MemberAttendanceItem> { Item("present"), Item("present"), Item("absent"), Item("excused"), Item("present") };

        Assert.Equal("Prisutan: 3 · Odsutan: 1 · Opravdano: 1", MemberHistoryTexts.Summary(items));
    }

    [Fact]
    public void The_summary_says_when_only_the_newest_200_are_counted()
    {
        var items = Enumerable.Range(0, 199).Select(_ => Item("present")).ToList();
        Assert.Equal("Prisutan: 199 · Odsutan: 0 · Opravdano: 0", MemberHistoryTexts.Summary(items));

        items.Add(Item("absent"));
        Assert.Equal("Prisutan: 199 · Odsutan: 1 · Opravdano: 0 (zadnjih 200 termina)", MemberHistoryTexts.Summary(items));
    }
}

public class StaffMemberHistoryApiTests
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

    [Fact]
    public async Task Bringing_a_member_back_posts_to_the_rejoin_address_and_reads_the_member()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK,
            "{\"id\":9,\"fullName\":\"Ana Horvat\",\"dateOfBirth\":\"1995-05-05\",\"joinedOn\":\"2024-01-10\",\"leftOn\":null,\"membershipCategory\":null,\"oib\":null}"));

        var member = await client.RejoinMemberAsync(9);

        var seen = handler.Seen[0];
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal("/api/members/9/rejoin", seen.Path);
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Null(member.LeftOn);
        Assert.Equal(new DateOnly(2024, 1, 10), member.JoinedOn);
    }

    [Fact]
    public async Task The_servers_refusal_to_bring_a_member_back_is_shown_as_it_is()
    {
        var (client, _) = await MakeAsync(_ => Json(HttpStatusCode.Conflict, "{\"title\":\"Član nije otišao iz kluba.\"}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.RejoinMemberAsync(9));

        Assert.Equal("Član nije otišao iz kluba.", ex.Message);
    }

    [Fact]
    public async Task The_attendance_history_is_read_with_time_group_and_status()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK,
            "[{\"sessionId\":5,\"groupId\":2,\"startsAt\":\"2026-12-15T17:00:00+00:00\",\"status\":\"present\"}," +
            "{\"sessionId\":4,\"groupId\":3,\"startsAt\":\"2026-12-13T17:00:00+00:00\",\"status\":\"absent\"}]"));

        var items = await client.GetMemberAttendanceAsync(9);

        Assert.Equal("/api/members/9/attendance", handler.Seen[0].Path);
        Assert.Equal(2, items.Count);
        Assert.Equal(5L, items[0].SessionId);
        Assert.Equal(2L, items[0].GroupId);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 17, 0, 0, TimeSpan.Zero), items[0].StartsAt);
        Assert.Equal("present", items[0].Status);
        Assert.Equal("absent", items[1].Status);
    }
}
