using System.Net;
using System.Text;
using System.Text.Json;
using UfcX.Client;

namespace UfcX.Tests;

public class AttendanceTextsTests
{
    [Fact]
    public void One_tap_cycles_through_the_statuses()
    {
        Assert.Equal("present", AttendanceTexts.NextStatus(null));
        Assert.Equal("absent", AttendanceTexts.NextStatus("present"));
        Assert.Equal("excused", AttendanceTexts.NextStatus("absent"));
        Assert.Equal("present", AttendanceTexts.NextStatus("excused"));
    }

    [Fact]
    public void Labels_are_in_croatian()
    {
        Assert.Equal("Prisutan", AttendanceTexts.Label("present"));
        Assert.Equal("Odsutan", AttendanceTexts.Label("absent"));
        Assert.Equal("Opravdano", AttendanceTexts.Label("excused"));
        Assert.Equal("Nije označeno", AttendanceTexts.Label(null));
    }

    [Fact]
    public void A_session_is_described_in_local_time()
    {
        var zagreb = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zagreb");
        var s = new SessionSummary(1, 1, new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 14, 18, 30, 0, TimeSpan.Zero), null);
        Assert.Equal("pon 14.12.2026. 18:00–19:30", AttendanceTexts.Describe(s, zagreb));
    }

    [Fact]
    public void The_summary_counts_every_status()
    {
        Assert.Equal("Prisutno: 2 · Odsutno: 1 · Opravdano: 1 · Neoznačeno: 1",
            AttendanceTexts.Summary(["present", "present", "absent", "excused", null]));
        Assert.Equal("Prisutno: 0 · Odsutno: 0 · Opravdano: 0 · Neoznačeno: 0", AttendanceTexts.Summary([]));
    }

    [Fact]
    public void Only_marked_members_are_sent()
    {
        var (entries, error) = AttendanceTexts.BuildEntries([(1, "present"), (2, null), (3, "excused")]);
        Assert.Null(error);
        Assert.Equal([new AttendanceEntry(1, "present"), new AttendanceEntry(3, "excused")], entries);
    }

    [Fact]
    public void Nothing_marked_is_an_error()
    {
        var (entries, error) = AttendanceTexts.BuildEntries([(1, null), (2, null)]);
        Assert.Equal(0, entries.Count);
        Assert.Equal("Označi barem jednog člana.", error);
    }

    [Fact]
    public void More_than_500_members_is_an_error()
    {
        var rows = Enumerable.Range(1, 501).Select(i => ((long)i, (string?)"present"));
        Assert.NotNull(AttendanceTexts.BuildEntries(rows).Error);
        Assert.Null(AttendanceTexts.BuildEntries(rows.Take(500)).Error);
    }

    [Fact]
    public void A_new_session_uses_the_local_time_zone_offset()
    {
        var zagreb = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zagreb");
        var (start, end, error) = AttendanceTexts.NewSession(new DateOnly(2026, 7, 1), new TimeSpan(18, 0, 0), 90, zagreb);
        Assert.Null(error);
        Assert.Equal(TimeSpan.FromHours(2), start.Offset);          // summer time
        Assert.Equal(new DateTimeOffset(2026, 7, 1, 16, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(start.AddMinutes(90), end);

        var (winter, _, _) = AttendanceTexts.NewSession(new DateOnly(2026, 12, 1), new TimeSpan(18, 0, 0), 60, zagreb);
        Assert.Equal(TimeSpan.FromHours(1), winter.Offset);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(361)]
    [InlineData(-5)]
    public void A_new_session_must_last_between_a_minute_and_six_hours(int minutes)
    {
        var (_, _, error) = AttendanceTexts.NewSession(new DateOnly(2026, 7, 1), new TimeSpan(18, 0, 0), minutes, TimeZoneInfo.Utc);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(360)]
    public void The_limits_of_the_length_are_allowed(int minutes)
    {
        var (_, _, error) = AttendanceTexts.NewSession(new DateOnly(2026, 7, 1), new TimeSpan(18, 0, 0), minutes, TimeZoneInfo.Utc);
        Assert.Null(error);
    }
}

public class SessionPickTests
{
    private static SessionSummary S(long id, int day) =>
        new(id, 1, new DateTimeOffset(2026, 12, day, 18, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, day, 19, 0, 0, TimeSpan.Zero), null);

    [Fact]
    public void The_closest_session_is_opened_first()
    {
        var now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(15, AttendanceTexts.PickDefault([S(1, 10), S(15, 15), S(3, 20)], now)!.Id);
        Assert.Equal(2, AttendanceTexts.PickDefault([S(1, 1), S(2, 14), S(3, 28)], now)!.Id);
    }

    [Fact]
    public void A_tie_goes_to_the_earlier_session()
    {
        var now = new DateTimeOffset(2026, 12, 15, 18, 0, 0, TimeSpan.Zero);
        Assert.Equal(1, AttendanceTexts.PickDefault([S(2, 16), S(1, 14)], now)!.Id);
    }

    [Fact]
    public void No_sessions_means_none()
    {
        Assert.Null(AttendanceTexts.PickDefault([], DateTimeOffset.UtcNow));
    }
}

public class StaffAttendanceApiTests
{
    private sealed class Handler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method, request.RequestUri!.PathAndQuery, body));
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static ApiClient Client(Handler handler)
    {
        var store = new InMemoryTokenStore();
        store.SaveAsync(new Session("t", DateTimeOffset.UtcNow.AddHours(1))).GetAwaiter().GetResult();
        return new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://server.invalid/") }, store);
    }

    [Fact]
    public async Task Sessions_are_requested_without_a_period_by_default()
    {
        var handler = new Handler((_, _) => Json("[]"));
        await Client(handler).GetSessionsAsync(7);
        Assert.Equal("/api/groups/7/sessions", handler.Calls[0].Url);
    }

    [Fact]
    public async Task The_period_is_sent_url_encoded()
    {
        var handler = new Handler((_, _) => Json("[]"));
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(1));
        var to = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.FromHours(1));
        await Client(handler).GetSessionsAsync(7, from, to);

        var url = handler.Calls[0].Url;
        Assert.Contains("from=2026-11-30T23%3A00%3A00.0000000%2B00%3A00", url);
        Assert.Contains("&to=2026-12-30T23%3A00%3A00.0000000%2B00%3A00", url);
        Assert.False(url.Contains('+'));
    }

    [Fact]
    public async Task Sessions_are_read_from_the_json()
    {
        var handler = new Handler((_, _) => Json(
            """[{"id":5,"groupId":7,"startsAt":"2026-12-14T17:00:00+00:00","endsAt":"2026-12-14T18:30:00+00:00","trainerUserId":3}]"""));
        var list = await Client(handler).GetSessionsAsync(7);
        Assert.Equal(1, list.Count);
        var s = list[0];
        Assert.Equal(5, s.Id);
        Assert.Equal(3, s.TrainerUserId);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero), s.StartsAt);
    }

    [Fact]
    public async Task A_new_session_is_posted_to_the_group()
    {
        var handler = new Handler((_, _) => Json(
            """{"id":9,"groupId":7,"startsAt":"2026-12-14T17:00:00+00:00","endsAt":"2026-12-14T18:00:00+00:00","trainerUserId":null}"""));
        var start = new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero);
        var created = await Client(handler).CreateSessionAsync(7, start, start.AddHours(1));

        Assert.Equal(9, created.Id);
        Assert.Equal(HttpMethod.Post, handler.Calls[0].Method);
        Assert.Equal("/api/groups/7/sessions", handler.Calls[0].Url);
        using var body = JsonDocument.Parse(handler.Calls[0].Body!);
        Assert.Equal(start, body.RootElement.GetProperty("startsAt").GetDateTimeOffset());
        Assert.Equal(start.AddHours(1), body.RootElement.GetProperty("endsAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_new_session_is_always_sent_in_utc_whatever_the_local_offset()
    {
        var handler = new Handler((_, _) => Json(
            """{"id":9,"groupId":7,"startsAt":"2026-07-01T16:00:00+00:00","endsAt":"2026-07-01T17:00:00+00:00","trainerUserId":null}"""));
        var local = new DateTimeOffset(2026, 7, 1, 18, 0, 0, TimeSpan.FromHours(2));
        await Client(handler).CreateSessionAsync(7, local, local.AddHours(1));

        using var body = JsonDocument.Parse(handler.Calls[0].Body!);
        Assert.Equal("2026-07-01T16:00:00+00:00", body.RootElement.GetProperty("startsAt").GetString());
        Assert.Equal("2026-07-01T17:00:00+00:00", body.RootElement.GetProperty("endsAt").GetString());
    }

    [Fact]
    public async Task Attendance_is_read_with_unmarked_members_as_null()
    {
        var handler = new Handler((_, _) => Json(
            """[{"memberId":1,"fullName":"Ana Anić","status":"present"},{"memberId":2,"fullName":"Ivo Ivić","status":null}]"""));
        var rows = await Client(handler).GetAttendanceAsync(5);

        Assert.Equal("/api/sessions/5/attendance", handler.Calls[0].Url);
        Assert.Equal("present", rows[0].Status);
        Assert.Null(rows[1].Status);
    }

    [Fact]
    public async Task Attendance_is_saved_with_a_put_and_the_new_list_is_returned()
    {
        var handler = new Handler((_, _) => Json("""[{"memberId":1,"fullName":"Ana Anić","status":"absent"}]"""));
        var rows = await Client(handler).RecordAttendanceAsync(5, [new AttendanceEntry(1, "absent")]);

        Assert.Equal(HttpMethod.Put, handler.Calls[0].Method);
        Assert.Equal("/api/sessions/5/attendance", handler.Calls[0].Url);
        using var body = JsonDocument.Parse(handler.Calls[0].Body!);
        var entry = body.RootElement.GetProperty("entries")[0];
        Assert.Equal(1, entry.GetProperty("memberId").GetInt64());
        Assert.Equal("absent", entry.GetProperty("status").GetString());
        Assert.Equal("absent", rows[0].Status);
    }
}
