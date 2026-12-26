using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class InvitationTextsTests
{
    private static readonly DateTimeOffset Expires = new(2027, 1, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_guardian_can_only_be_offered_for_a_minor()
    {
        Assert.Equal(new[] { "member", "guardian" }, InvitationTexts.RolesFor(17).ToArray());
        Assert.Equal(new[] { "member", "guardian" }, InvitationTexts.RolesFor(0).ToArray());
        Assert.Equal(new[] { "member" }, InvitationTexts.RolesFor(18).ToArray());
        Assert.Equal(new[] { "member" }, InvitationTexts.RolesFor(40).ToArray());
        Assert.Equal(new[] { "member" }, InvitationTexts.RolesFor(null).ToArray());
    }

    [Fact]
    public void Roles_have_readable_names()
    {
        Assert.Equal("Član", InvitationTexts.RoleLabel("member"));
        Assert.Equal("Skrbnik (roditelj)", InvitationTexts.RoleLabel("guardian"));
        Assert.Equal("Trener", InvitationTexts.RoleLabel("trainer"));
    }

    [Fact]
    public void An_email_is_checked_like_the_server_does()
    {
        Assert.Null(InvitationTexts.ValidateEmail("ana@club.test"));
        Assert.Null(InvitationTexts.ValidateEmail("  ana@club.test  "));
        Assert.Equal("Upiši e-poštu.", InvitationTexts.ValidateEmail(""));
        Assert.Equal("Upiši e-poštu.", InvitationTexts.ValidateEmail("   "));
        Assert.Equal("Upiši e-poštu.", InvitationTexts.ValidateEmail(null));
        Assert.Equal("Neispravna e-pošta.", InvitationTexts.ValidateEmail("ana"));
        Assert.Equal("Neispravna e-pošta.", InvitationTexts.ValidateEmail("Ana <ana@club.test>"));
    }

    [Fact]
    public void A_password_has_the_length_the_server_wants_and_must_be_repeated()
    {
        Assert.Null(InvitationTexts.ValidatePassword("0123456789", "0123456789"));
        Assert.Equal("Lozinka mora imati najmanje 10 znakova.", InvitationTexts.ValidatePassword("012345678", "012345678"));
        Assert.Equal("Lozinka mora imati najmanje 10 znakova.", InvitationTexts.ValidatePassword("", ""));
        Assert.Equal("Lozinka mora imati najmanje 10 znakova.", InvitationTexts.ValidatePassword(null, null));
        Assert.Null(InvitationTexts.ValidatePassword(new string('a', 128), new string('a', 128)));
        Assert.Equal("Lozinka smije imati najviše 128 znakova.", InvitationTexts.ValidatePassword(new string('a', 129), new string('a', 129)));
        Assert.Equal("Lozinke se ne podudaraju.", InvitationTexts.ValidatePassword("0123456789", "0123456780"));
    }

    [Fact]
    public void The_accept_form_reports_the_first_problem_in_the_order_of_the_fields()
    {
        Assert.Equal("Upiši kod pozivnice.", InvitationTexts.ValidateAccept("  ", "Ana", "0123456789", "0123456789"));
        Assert.Equal("Upiši ime i prezime.", InvitationTexts.ValidateAccept("abc", " ", "0123456789", "0123456789"));
        Assert.Equal("Lozinke se ne podudaraju.", InvitationTexts.ValidateAccept("abc", "Ana", "0123456789", "x"));
        Assert.Null(InvitationTexts.ValidateAccept("abc", "Ana", "0123456789", "0123456789"));
    }

    [Fact]
    public void A_code_copied_from_a_message_is_cleaned()
    {
        Assert.Equal("abc-DEF_123", InvitationTexts.NormalizeToken("  abc-DEF_123\n"));
        Assert.Equal("abcdef", InvitationTexts.NormalizeToken("abc\r\ndef"));
        Assert.Equal("abc", InvitationTexts.NormalizeToken("\"abc\""));
        Assert.Equal("abc", InvitationTexts.NormalizeToken("<abc>"));
        Assert.Equal("", InvitationTexts.NormalizeToken(null));
    }

    [Fact]
    public void The_message_to_the_person_has_the_server_the_code_and_the_expiry()
    {
        var text = InvitationTexts.ShareMessage("https://klub.hr", "TOKEN123", Expires, TimeZoneInfo.Utc);

        Assert.Contains("Adresa poslužitelja: https://klub.hr", text);
        Assert.Contains("Kod pozivnice: TOKEN123", text);
        Assert.Contains("vrijedi do 07.01.2027.", text);
        Assert.Contains("\"Imam pozivnicu\"", text);
    }

    [Fact]
    public void The_expiry_date_follows_the_given_time_zone()
    {
        var late = new DateTimeOffset(2027, 1, 7, 23, 30, 0, TimeSpan.Zero);
        var zagreb = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");

        Assert.Equal("07.01.2027.", InvitationTexts.ExpiresText(late, TimeZoneInfo.Utc));
        Assert.Equal("08.01.2027.", InvitationTexts.ExpiresText(late, zagreb));
    }
}

public class InvitationsApiTests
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

    private static async Task<(ApiClient Client, Handler Handler, InMemoryTokenStore Tokens)> MakeAsync(
        Func<HttpRequestMessage, HttpResponseMessage> respond, bool signedIn = true)
    {
        var tokens = new InMemoryTokenStore();
        if (signedIn) await tokens.SaveAsync(new Session("tok", DateTimeOffset.UtcNow.AddHours(1)));
        var handler = new Handler(respond);
        return (new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, tokens), handler, tokens);
    }

    [Fact]
    public async Task An_invitation_is_sent_with_the_trimmed_email_the_role_and_the_member()
    {
        var (client, handler, _) = await MakeAsync(_ => Json(HttpStatusCode.Created,
            "{\"id\":4,\"token\":\"TOK\",\"expiresAt\":\"2027-01-07T12:00:00+00:00\"}"));

        var created = await client.InviteAsync("  ana@club.test ", "guardian", 7);

        var seen = handler.Seen[0];
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal("/api/invitations", seen.Path);
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Contains("\"email\":\"ana@club.test\"", seen.Body);
        Assert.Contains("\"role\":\"guardian\"", seen.Body);
        Assert.Contains("\"memberId\":7", seen.Body);
        Assert.Equal("TOK", created.Token);
        Assert.Equal(4L, created.Id);
    }

    [Fact]
    public async Task A_trainer_is_invited_for_the_club_without_a_member()
    {
        var (client, handler, _) = await MakeAsync(_ => Json(HttpStatusCode.Created,
            "{\"id\":5,\"token\":\"TOK2\",\"expiresAt\":\"2027-01-07T12:00:00+00:00\"}"));

        var created = await client.InviteTrainerAsync(" novi.trener@club.test ");

        var seen = handler.Seen[0];
        Assert.Equal("/api/invitations", seen.Path);
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Contains("\"email\":\"novi.trener@club.test\"", seen.Body);
        Assert.Contains("\"role\":\"trainer\"", seen.Body);
        Assert.Contains("\"memberId\":null", seen.Body);
        Assert.Equal("TOK2", created.Token);
    }

    [Fact]
    public async Task The_servers_refusal_of_an_invitation_is_shown_as_it_is()
    {
        var (client, _, _) = await MakeAsync(_ => Json(HttpStatusCode.Conflict, "{\"title\":\"Član već ima račun.\"}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.InviteAsync("ana@club.test", "member", 7));

        Assert.Equal("Član već ima račun.", ex.Message);
    }

    [Fact]
    public async Task Accepting_sends_no_token_even_if_one_is_saved_and_cleans_the_code()
    {
        var (client, handler, _) = await MakeAsync(_ => Json(HttpStatusCode.Created, "{\"userId\":9,\"email\":\"ana@club.test\"}"));

        var accepted = await client.AcceptInvitationAsync(" \"ab c-d\" \n", "0123456789", " Ana Horvat ");

        var seen = handler.Seen[0];
        Assert.Equal("/api/auth/accept-invitation", seen.Path);
        Assert.Null(seen.Authorization);
        Assert.Contains("\"token\":\"abc-d\"", seen.Body);
        Assert.Contains("\"password\":\"0123456789\"", seen.Body);
        Assert.Contains("\"displayName\":\"Ana Horvat\"", seen.Body);
        Assert.Equal("ana@club.test", accepted.Email);
    }

    [Fact]
    public async Task Accepting_works_when_nobody_is_signed_in()
    {
        var (client, handler, _) = await MakeAsync(_ => Json(HttpStatusCode.Created, "{\"userId\":9,\"email\":\"ana@club.test\"}"), signedIn: false);

        await client.AcceptInvitationAsync("abc", "0123456789", "Ana");

        Assert.Equal(1, handler.Seen.Count);
    }

    [Fact]
    public async Task A_refused_invitation_says_so_and_does_not_end_a_saved_session()
    {
        var (client, _, tokens) = await MakeAsync(_ => Json(HttpStatusCode.BadRequest, "{\"title\":\"Pozivnica nije valjana ili je istekla.\"}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.AcceptInvitationAsync("abc", "0123456789", "Ana"));

        Assert.Equal("Pozivnica nije valjana ili je istekla.", ex.Message);
        Assert.NotNull(await tokens.LoadAsync());
    }

    [Fact]
    public async Task A_password_refusal_shows_the_field_message()
    {
        var (client, _, _) = await MakeAsync(_ => Json(HttpStatusCode.BadRequest,
            "{\"title\":\"One or more validation errors occurred.\",\"errors\":{\"password\":[\"Lozinka mora imati najmanje 10 znakova.\"]}}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.AcceptInvitationAsync("abc", "short", "Ana"));

        Assert.Equal("Lozinka mora imati najmanje 10 znakova.", MemberRules.Describe(ex));
    }

    [Fact]
    public void An_app_built_for_one_server_does_not_mention_the_address()
    {
        var text = InvitationTexts.ShareMessage("", "code123", DateTimeOffset.UnixEpoch, TimeZoneInfo.Utc);

        Assert.Contains("2. Kod pozivnice: code123", text);
        Assert.False(text.Contains("Adresa"));
    }
}
