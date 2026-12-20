using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class GroupChangeTextsTests
{
    private static SessionSummary Session(DateTimeOffset start, int minutes) => new(1, 2, start, start.AddMinutes(minutes), null);

    [Fact]
    public void An_inactive_sport_says_so_and_active_sports_come_first()
    {
        Assert.Equal("Boks", GroupChangeTexts.SportLine(new SportInfo(1, "Boks", true)));
        Assert.Equal("Judo · neaktivan", GroupChangeTexts.SportLine(new SportInfo(2, "Judo", false)));

        var sorted = GroupChangeTexts.SortSports([new SportInfo(1, "Judo", false), new SportInfo(2, "Taekwondo", true), new SportInfo(3, "boks", true)]);

        Assert.Equal(new[] { 3L, 2L, 1L }, sorted.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void The_actions_depend_on_whether_it_is_active()
    {
        Assert.Equal(new[] { GroupChangeTexts.ActionRename, GroupChangeTexts.ActionDeactivate }, GroupChangeTexts.Actions(true));
        Assert.Equal(new[] { GroupChangeTexts.ActionRename, GroupChangeTexts.ActionActivate }, GroupChangeTexts.Actions(false));
        Assert.Equal("Deaktiviraj grupu", GroupChangeTexts.ToggleGroupText(true));
        Assert.Equal("Aktiviraj grupu", GroupChangeTexts.ToggleGroupText(false));
    }

    [Fact]
    public void The_confirmations_name_what_is_changed_and_what_stays()
    {
        var group = GroupChangeTexts.DeactivateGroupConfirm("Početnici");
        Assert.Contains("Početnici", group);
        Assert.Contains("ostaju", group);
        Assert.Contains("Boks", GroupChangeTexts.DeactivateSportConfirm("Boks"));
        var cancel = GroupChangeTexts.CancelSessionConfirm("pon 15.12.2026. 18:00–19:30");
        Assert.Contains("pon 15.12.2026. 18:00–19:30", cancel);
        Assert.Contains("dolasci", cancel);
    }

    [Fact]
    public void The_form_is_filled_with_the_length_and_the_local_start_of_the_training()
    {
        var zagreb = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zagreb");
        var session = Session(new DateTimeOffset(2026, 12, 15, 17, 0, 0, TimeSpan.Zero), 90);

        Assert.Equal(90, GroupChangeTexts.Minutes(session));
        var (day, time) = GroupChangeTexts.LocalStart(session, zagreb);
        Assert.Equal(new DateTime(2026, 12, 15), day);
        Assert.Equal(new TimeSpan(18, 0, 0), time);
        // 23:30 UTC is already the next day in Zagreb
        var late = GroupChangeTexts.LocalStart(Session(new DateTimeOffset(2026, 12, 15, 23, 30, 0, TimeSpan.Zero), 60), zagreb);
        Assert.Equal(new DateTime(2026, 12, 16), late.Day);
        Assert.Equal(new TimeSpan(0, 30, 0), late.Time);
    }
}

public class StaffGroupChangesApiTests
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
    public async Task Updating_a_sport_puts_the_name_and_the_flag()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK, "{\"id\":4,\"name\":\"Boks\",\"isActive\":false}"));

        var sport = await client.UpdateSportAsync(4, "Boks", false);

        var seen = handler.Seen.Single();
        Assert.Equal(HttpMethod.Put, seen.Method);
        Assert.Equal("/api/sports/4", seen.Path);
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Contains("\"name\":\"Boks\"", seen.Body);
        Assert.Contains("\"isActive\":false", seen.Body);
        Assert.False(sport.IsActive);
    }

    [Fact]
    public async Task Updating_a_group_puts_the_name_and_the_flag_and_reads_the_group()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK,
            "{\"id\":7,\"name\":\"Napredni\",\"sportId\":4,\"sportName\":\"Boks\",\"isActive\":true}"));

        var group = await client.UpdateGroupAsync(7, "Napredni", true);

        var seen = handler.Seen.Single();
        Assert.Equal(HttpMethod.Put, seen.Method);
        Assert.Equal("/api/groups/7", seen.Path);
        Assert.Contains("\"isActive\":true", seen.Body);
        Assert.Equal("Napredni", group.Name);
    }

    [Fact]
    public async Task Moving_a_session_sends_utc_times()
    {
        var (client, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK,
            "{\"id\":9,\"groupId\":7,\"startsAt\":\"2026-12-15T17:00:00+00:00\",\"endsAt\":\"2026-12-15T18:30:00+00:00\",\"trainerUserId\":null}"));
        var local = new DateTimeOffset(2026, 12, 15, 18, 0, 0, TimeSpan.FromHours(1));

        var session = await client.UpdateSessionAsync(9, local, local.AddMinutes(90));

        var seen = handler.Seen.Single();
        Assert.Equal(HttpMethod.Put, seen.Method);
        Assert.Equal("/api/sessions/9", seen.Path);
        Assert.Contains("2026-12-15T17:00:00", seen.Body);
        Assert.Contains("2026-12-15T18:30:00", seen.Body);
        Assert.Equal(9, session.Id);
    }

    [Fact]
    public async Task Cancelling_a_session_deletes_it()
    {
        var (client, handler) = await MakeAsync(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        await client.CancelSessionAsync(9);

        var seen = handler.Seen.Single();
        Assert.Equal(HttpMethod.Delete, seen.Method);
        Assert.Equal("/api/sessions/9", seen.Path);
    }

    [Fact]
    public async Task The_servers_refusal_to_cancel_is_shown_as_it_is()
    {
        var (client, _) = await MakeAsync(_ => Json(HttpStatusCode.Conflict,
            "{\"title\":\"Za ovaj trening su vec evidentirani dolasci.\",\"status\":409}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.CancelSessionAsync(9));

        Assert.Equal(HttpStatusCode.Conflict, ex.Status);
        Assert.Contains("evidentirani", ex.Message);
    }
}
