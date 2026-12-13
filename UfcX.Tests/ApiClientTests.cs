using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class ApiClientTests
{
    private sealed record Seen(HttpMethod Method, string PathAndQuery, string? Authorization, string? Body);

    /// <summary>Stands in for the server: records what was asked and answers with what the test says.</summary>
    private sealed class FakeServer(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Seen(request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(), body));
            return respond(request);
        }
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset Start = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string LoginJson(DateTimeOffset expires, string token = "tok123") =>
        "{\"accessToken\":\"" + token + "\",\"expiresAt\":\"" + expires.ToString("O") + "\"," +
        "\"user\":{\"id\":7,\"email\":\"ana@club.test\",\"displayName\":\"Ana\",\"clubId\":1,\"roles\":[\"member\"]}}";

    private sealed record Rig(ApiClient Client, FakeServer Server, InMemoryTokenStore Tokens, FakeTime Time, List<string> Events);

    private static Rig Make(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var server = new FakeServer(respond);
        var tokens = new InMemoryTokenStore();
        var time = new FakeTime(Start);
        var client = new ApiClient(new HttpClient(server) { BaseAddress = new Uri("https://api.test/") }, tokens, time);
        var events = new List<string>();
        client.SessionExpired += () => events.Add("expired");
        return new Rig(client, server, tokens, time, events);
    }

    private static async Task<Rig> SignedInAsync(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var rig = Make(r => r.RequestUri!.AbsolutePath == "/api/auth/login" ? Json(HttpStatusCode.OK, LoginJson(Start.AddHours(1))) : respond(r));
        await rig.Client.LoginAsync("ana@club.test", "pw");
        rig.Server.Requests.Clear();
        return rig;
    }

    // ----- signing in
    [Fact]
    public async Task Login_sends_the_email_and_password_as_camel_case_json_and_keeps_the_token()
    {
        var rig = Make(_ => Json(HttpStatusCode.OK, LoginJson(Start.AddHours(1))));

        var response = await rig.Client.LoginAsync("  ana@club.test ", "pw");

        var seen = rig.Server.Requests[0];
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal("/api/auth/login", seen.PathAndQuery);
        Assert.Equal("""{"email":"ana@club.test","password":"pw","clubId":null}""", seen.Body);
        Assert.Equal("Ana", response.User.DisplayName);
        Assert.Equal("tok123", (await rig.Tokens.LoadAsync())!.AccessToken);
        Assert.True(await rig.Client.IsSignedInAsync());
    }

    [Fact]
    public async Task A_wrong_password_shows_the_servers_message_and_stores_nothing()
    {
        var rig = Make(_ => Json(HttpStatusCode.Unauthorized, """{"title":"Neispravna e-pošta ili lozinka.","status":401}"""));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.LoginAsync("ana@club.test", "bad"));

        Assert.Equal("Neispravna e-pošta ili lozinka.", error.Message);
        Assert.True(error.IsUnauthorized);
        Assert.Null(await rig.Tokens.LoadAsync());
        Assert.Equal(0, rig.Events.Count);   // a failed login is not an expired session
    }

    [Fact]
    public async Task Login_never_sends_an_old_token()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, "{}"));

        await rig.Client.LoginAsync("ana@club.test", "pw");

        Assert.Equal(null, rig.Server.Requests[0].Authorization);
    }

    [Fact]
    public async Task After_signing_in_every_call_carries_the_token()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, "[]"));

        await rig.Client.GetNotificationsAsync();

        Assert.Equal("Bearer tok123", rig.Server.Requests[0].Authorization);
    }

    [Fact]
    public async Task Logging_out_forgets_the_token()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, "[]"));

        await rig.Client.LogoutAsync();

        Assert.False(await rig.Client.IsSignedInAsync());
        Assert.Null(await rig.Tokens.LoadAsync());
    }

    // ----- expiry
    [Fact]
    public async Task Without_a_token_the_server_is_not_asked_and_the_session_counts_as_expired()
    {
        var rig = Make(_ => Json(HttpStatusCode.OK, "[]"));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetNotificationsAsync());

        Assert.True(error.IsUnauthorized);
        Assert.Equal(ErrorMessages.SessionExpired, error.Message);
        Assert.Equal(0, rig.Server.Requests.Count);
        Assert.Equal(1, rig.Events.Count);
    }

    [Fact]
    public async Task A_token_past_its_expiry_is_not_sent()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, "[]"));
        rig.Time.Now = Start.AddHours(2);

        await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetNotificationsAsync());

        Assert.Equal(0, rig.Server.Requests.Count);
        Assert.False(await rig.Client.IsSignedInAsync());
        Assert.Null(await rig.Tokens.LoadAsync());
    }

    [Fact]
    public async Task The_token_is_valid_until_the_expiry_time()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, "[]"));

        rig.Time.Now = Start.AddMinutes(59);
        Assert.True(await rig.Client.IsSignedInAsync());
        rig.Time.Now = Start.AddHours(1);
        Assert.False(await rig.Client.IsSignedInAsync());
    }

    [Fact]
    public async Task When_the_server_refuses_the_token_it_is_dropped_and_the_app_is_told()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.Unauthorized, ""));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());

        Assert.Equal(ErrorMessages.SessionExpired, error.Message);
        Assert.Null(await rig.Tokens.LoadAsync());
        Assert.Equal(1, rig.Events.Count);
    }

    // ----- errors
    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    public async Task A_failure_without_a_message_gets_a_text_for_its_status(int status)
    {
        var rig = await SignedInAsync(_ => new HttpResponseMessage((HttpStatusCode)status));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());

        Assert.Equal((HttpStatusCode)status, error.Status);
        Assert.Equal(ErrorMessages.ForStatus((HttpStatusCode)status), error.Message);
    }

    [Fact]
    public async Task A_message_the_server_wrote_on_purpose_is_shown_as_it_is()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.Conflict, """{"title":"Član je već na popisu za ovo natjecanje.","status":409}"""));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.PostAsync("api/competitions/1/entries", new { memberId = 1 }));

        Assert.Equal("Član je već na popisu za ovo natjecanje.", error.Message);
    }

    [Fact]
    public async Task A_refused_form_gives_the_first_message_and_the_messages_per_field()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.BadRequest,
            """{"title":"One or more validation errors occurred.","status":400,"errors":{"name":["Naziv je obavezan."],"endsOn":["Kraj ne može biti prije početka."]}}"""));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.PostAsync<object>("api/competitions", new { name = "" }));

        Assert.Equal("Naziv je obavezan.", error.Message);
        Assert.Equal("Kraj ne može biti prije početka.", error.FieldErrors["endsOn"][0]);
    }

    [Theory]
    [InlineData("Not Found")]
    [InlineData("Bad Request")]
    [InlineData("Internal Server Error")]
    [InlineData("Too Many Requests")]
    public async Task A_framework_title_is_replaced_by_a_text_for_people(string title)
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.NotFound, $$"""{"title":"{{title}}","status":404}"""));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());

        Assert.Equal(ErrorMessages.ForStatus(HttpStatusCode.NotFound), error.Message);
    }

    [Fact]
    public async Task An_error_page_that_is_not_json_gives_the_status_text()
    {
        var rig = await SignedInAsync(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>bad gateway</html>") });

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());

        Assert.Equal(ErrorMessages.ForStatus(HttpStatusCode.BadGateway), error.Message);
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_gives_a_clear_message()
    {
        var rig = await SignedInAsync(_ => throw new HttpRequestException("no route"));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());

        Assert.True(error.IsNotReachable);
        Assert.Equal(ErrorMessages.NotReachable, error.Message);
        Assert.Equal(0, rig.Events.Count);   // being offline does not sign anyone out
        Assert.True(await rig.Client.IsSignedInAsync());
    }

    [Fact]
    public async Task A_timeout_is_reported_as_not_reachable()
    {
        var rig = await SignedInAsync(_ => throw new TaskCanceledException("timed out"));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());

        Assert.True(error.IsNotReachable);
    }

    [Fact]
    public async Task When_the_person_cancels_it_is_not_turned_into_an_error_message()
    {
        using var cancel = new CancellationTokenSource();
        // the person cancels while the call is under way, and the HttpClient reports it as a cancelled task
        var rig = await SignedInAsync(_ =>
        {
            cancel.Cancel();
            throw new TaskCanceledException("cancelled", null, cancel.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Client.GetNotificationsAsync(false, cancel.Token));
    }

    [Fact]
    public async Task A_success_with_a_body_that_is_not_what_was_expected_is_an_error_not_a_crash()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, "this is not json"));

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());

        Assert.Equal("Poslužitelj je vratio neočekivan odgovor.", error.Message);
    }

    [Fact]
    public async Task An_empty_answer_where_data_was_expected_is_an_error()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, "null"));

        await Assert.ThrowsAsync<ApiException>(() => rig.Client.GetOverviewAsync());
    }

    // ----- what the app reads
    [Fact]
    public async Task The_overview_is_read_with_its_dates_and_lists()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, """
            {"userId":7,"displayName":"Ana","roles":["member"],"unreadNotifications":2,"members":[
              {"memberId":11,"fullName":"Ana Horvat","accessAs":"member","groups":["Početnici","BJJ"],
               "membership":{"standing":"ExpiringSoon","paidUntil":"2026-06-15","daysLeft":5,"amountDue":50.0,"currency":"EUR"},
               "medical":{"standing":"Active","validUntil":"2027-01-01","daysLeft":205},
               "consent":{"requiredKind":"member","present":false},
               "attention":["Membership","Consent"]}]}
            """));

        var overview = await rig.Client.GetOverviewAsync();

        Assert.Equal("/api/me/overview", rig.Server.Requests[0].PathAndQuery);
        Assert.Equal(2, overview.UnreadNotifications);
        var member = overview.Members[0];
        Assert.Equal("Ana Horvat", member.FullName);
        Assert.Equal(new DateOnly(2026, 6, 15), member.Membership.PaidUntil);
        Assert.Equal(50m, member.Membership.AmountDue);
        Assert.Equal("ExpiringSoon", member.Membership.Standing);
        Assert.Equal(2, member.Groups.Count);
        Assert.False(member.Consent.Present);
        Assert.Equal("Consent", member.Attention[1]);
    }

    [Fact]
    public async Task A_member_without_a_payment_or_exam_has_empty_dates()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, """
            {"userId":7,"displayName":"Ana","roles":["member"],"unreadNotifications":0,"members":[
              {"memberId":11,"fullName":"Ana","accessAs":"member","groups":[],
               "membership":{"standing":"None","paidUntil":null,"daysLeft":null,"amountDue":null,"currency":null},
               "medical":{"standing":"None","validUntil":null,"daysLeft":null},
               "consent":{"requiredKind":"member","present":true},"attention":[]}]}
            """));

        var member = (await rig.Client.GetOverviewAsync()).Members[0];

        Assert.Null(member.Membership.PaidUntil);
        Assert.Null(member.Membership.AmountDue);
        Assert.Null(member.Medical.ValidUntil);
    }

    [Fact]
    public async Task Notifications_are_asked_for_with_or_without_the_unread_filter()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.OK, """
            [{"id":5,"type":"membership_expiring","title":"Članarina ističe sutra","body":"b","relatedDate":"2026-06-11","memberId":11,"createdAt":"2026-06-10T08:00:00+00:00","readAt":null}]
            """));

        var all = await rig.Client.GetNotificationsAsync();
        await rig.Client.GetNotificationsAsync(unreadOnly: true);

        Assert.Equal("/api/notifications", rig.Server.Requests[0].PathAndQuery);
        Assert.Equal("/api/notifications?unreadOnly=true", rig.Server.Requests[1].PathAndQuery);
        Assert.Equal("Članarina ističe sutra", all[0].Title);
        Assert.Equal(new DateOnly(2026, 6, 11), all[0].RelatedDate);
        Assert.Null(all[0].ReadAt);
    }

    [Fact]
    public async Task Marking_a_notice_as_read_posts_to_its_address()
    {
        var rig = await SignedInAsync(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        await rig.Client.MarkNotificationReadAsync(5);

        Assert.Equal(HttpMethod.Post, rig.Server.Requests[0].Method);
        Assert.Equal("/api/notifications/5/read", rig.Server.Requests[0].PathAndQuery);
    }

    [Fact]
    public async Task A_post_sends_the_body_as_camel_case_json_and_reads_the_answer()
    {
        var rig = await SignedInAsync(_ => Json(HttpStatusCode.Created, """{"memberId":3,"status":"registered"}"""));

        var result = await rig.Client.PostAsync<Dictionary<string, object>>("api/competitions/1/entries", new { MemberId = 3, Category = "-80 kg" });

        Assert.Equal("""{"memberId":3,"category":"-80 kg"}""", rig.Server.Requests[0].Body);
        Assert.True(result.ContainsKey("status"));
    }
}
