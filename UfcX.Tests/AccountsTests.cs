using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class AccountTextsTests
{
    private static AccountInfo Account(bool active = true, bool self = false, bool canManage = true,
        string name = "Marko Trener", string[]? roles = null, string[]? members = null) =>
        new(7, "marko@klub.hr", name, roles ?? ["trainer"], members ?? [], active, self, canManage);

    private static InvitationInfo Invitation(string state = "pending", string? member = null, string? by = "Ana") =>
        new(3, "novi@klub.hr", "member", member is null ? null : 9, member, by,
            new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero), null, state);

    [Fact]
    public void Roles_have_croatian_names_and_unknown_ones_stay_as_they_are()
    {
        Assert.Equal("Administrator", AccountTexts.RoleLabel("admin"));
        Assert.Equal("Trener", AccountTexts.RoleLabel("trainer"));
        Assert.Equal("Član", AccountTexts.RoleLabel("member"));
        Assert.Equal("Skrbnik (roditelj)", AccountTexts.RoleLabel("guardian"));
        Assert.Equal("nesto", AccountTexts.RoleLabel("nesto"));
        Assert.Equal("Trener, Član", AccountTexts.RolesText(["trainer", "member"]));
    }

    [Fact]
    public void Changing_a_password_needs_the_current_one_a_valid_new_one_that_matches_and_differs()
    {
        Assert.Equal("Upiši trenutnu lozinku.", AccountTexts.ValidateChange("", "dovoljno-duga-1", "dovoljno-duga-1"));
        Assert.Equal("Upiši trenutnu lozinku.", AccountTexts.ValidateChange(null, "dovoljno-duga-1", "dovoljno-duga-1"));
        Assert.Contains("najmanje", AccountTexts.ValidateChange("stara-lozinka-1", "kratka", "kratka"));
        Assert.Equal("Lozinke se ne podudaraju.", AccountTexts.ValidateChange("stara-lozinka-1", "dovoljno-duga-1", "dovoljno-duga-2"));
        Assert.Equal("Nova lozinka mora biti drugačija od trenutne.", AccountTexts.ValidateChange("dovoljno-duga-1", "dovoljno-duga-1", "dovoljno-duga-1"));
        Assert.Null(AccountTexts.ValidateChange("stara-lozinka-1", "dovoljno-duga-1", "dovoljno-duga-1"));
    }

    [Fact]
    public void The_title_is_the_name_or_the_email_and_the_subtitle_lists_roles_email_and_members()
    {
        Assert.Equal("Marko Trener", AccountTexts.Title(Account()));
        Assert.Equal("marko@klub.hr", AccountTexts.Title(Account(name: "  ")));
        Assert.Equal("Trener · marko@klub.hr", AccountTexts.Subtitle(Account()));
        Assert.Equal("Član · marko@klub.hr · Ana Horvat, Ivo Ivić",
            AccountTexts.Subtitle(Account(roles: ["member"], members: ["Ana Horvat", "Ivo Ivić"])));
    }

    [Fact]
    public void The_status_says_whose_account_it_is_and_whether_it_is_active()
    {
        Assert.Equal("Aktivan", AccountTexts.StatusText(Account()));
        Assert.Equal(Tone.Good, AccountTexts.StatusTone(Account()));
        Assert.Equal("Deaktiviran", AccountTexts.StatusText(Account(active: false)));
        Assert.Equal(Tone.Bad, AccountTexts.StatusTone(Account(active: false)));
        Assert.Equal("Tvoj račun", AccountTexts.StatusText(Account(self: true)));
        Assert.Equal(Tone.Neutral, AccountTexts.StatusTone(Account(self: true)));
    }

    [Fact]
    public void An_active_account_can_be_reset_or_deactivated_and_a_deactivated_one_activated()
    {
        Assert.Equal(new[] { AccountTexts.ActionReset, AccountTexts.ActionDeactivate }, AccountTexts.Actions(Account()).ToArray());
        Assert.Equal(new[] { AccountTexts.ActionReset, AccountTexts.ActionActivate }, AccountTexts.Actions(Account(active: false)).ToArray());
    }

    [Fact]
    public void An_account_that_cannot_be_managed_has_no_actions()
    {
        Assert.Equal(0, AccountTexts.Actions(Account(canManage: false)).Count);
        Assert.Equal(0, AccountTexts.Actions(Account(self: true, canManage: false)).Count);
    }

    [Fact]
    public void The_confirmations_name_the_person_and_the_result_shows_the_password()
    {
        var account = Account();

        Assert.Contains("Marko Trener", AccountTexts.ResetConfirm(account));
        Assert.Contains("Marko Trener", AccountTexts.DeactivateConfirm(account));
        Assert.Contains("odmah", AccountTexts.DeactivateConfirm(account));
        var result = AccountTexts.ResetResult(account, "Abcd2345Efgh6789");
        Assert.Contains("Abcd2345Efgh6789", result);
        Assert.Contains("Marko Trener", result);
        Assert.Contains("samo sada", result);
    }

    [Fact]
    public void The_summary_counts_the_deactivated_accounts()
    {
        Assert.Equal("Nema računa.", AccountTexts.AccountsSummary([]));
        Assert.Equal("Računa: 3 · deaktiviranih: 1", AccountTexts.AccountsSummary([Account(), Account(), Account(active: false)]));
    }

    [Fact]
    public void An_invitation_shows_who_it_is_for_and_who_sent_it()
    {
        Assert.Equal("novi@klub.hr · Član", AccountTexts.InvitationTitle(Invitation()));
        Assert.Equal("Za člana: Ana Horvat · poslao: Ana", AccountTexts.InvitationDetails(Invitation(member: "Ana Horvat")));
        Assert.Equal("poslao: Ana", AccountTexts.InvitationDetails(Invitation()));
        Assert.Equal("", AccountTexts.InvitationDetails(Invitation(by: null)));
    }

    [Fact]
    public void The_state_of_an_invitation_has_a_text_and_a_colour_in_the_clubs_zone()
    {
        var zone = TimeZoneInfo.Utc;

        Assert.Equal("Čeka prihvaćanje, vrijedi do 08.12.2026.", AccountTexts.InvitationState(Invitation(), zone));
        Assert.Equal("Prihvaćena", AccountTexts.InvitationState(Invitation("accepted"), zone));
        Assert.Equal("Istekla 08.12.2026.", AccountTexts.InvitationState(Invitation("expired"), zone));
        Assert.Equal("nesto", AccountTexts.InvitationState(Invitation("nesto"), zone));
        Assert.Equal(Tone.Warning, AccountTexts.InvitationTone(Invitation()));
        Assert.Equal(Tone.Good, AccountTexts.InvitationTone(Invitation("accepted")));
        Assert.Equal(Tone.Neutral, AccountTexts.InvitationTone(Invitation("expired")));
    }

    [Fact]
    public void Only_an_invitation_that_was_not_used_can_be_revoked()
    {
        Assert.True(AccountTexts.CanRevoke(Invitation()));
        Assert.True(AccountTexts.CanRevoke(Invitation("expired")));
        Assert.False(AccountTexts.CanRevoke(Invitation("accepted")));
        Assert.Contains("novi@klub.hr", AccountTexts.RevokeConfirm(Invitation()));
    }
}

public class AccountsApiTests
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
    public async Task Changing_the_password_posts_both_passwords_with_the_token()
    {
        var (api, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK,
            "{\"accessToken\":\"new\",\"expiresAt\":\"2030-01-01T00:00:00Z\",\"refreshToken\":\"r\"," +
            "\"user\":{\"id\":1,\"email\":\"a@b.test\",\"displayName\":\"Ana\",\"clubId\":1,\"roles\":[\"member\"]}}"));

        await api.ChangePasswordAsync("stara-lozinka-1", "nova-lozinka-22");

        var seen = handler.Seen.Single();
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal("/api/me/password", seen.Path);
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Contains("\"currentPassword\":\"stara-lozinka-1\"", seen.Body);
        Assert.Contains("\"newPassword\":\"nova-lozinka-22\"", seen.Body);
    }

    [Fact]
    public async Task A_wrong_current_password_comes_back_as_a_field_error()
    {
        var (api, _) = await MakeAsync(_ => Json(HttpStatusCode.BadRequest,
            "{\"errors\":{\"currentPassword\":[\"Trenutna lozinka nije tocna.\"]}}"));

        var ex = await Assert.ThrowsAsync<ApiException>(() => api.ChangePasswordAsync("x", "nova-lozinka-22"));

        Assert.Equal(HttpStatusCode.BadRequest, ex.Status);
        Assert.True(ex.FieldErrors.ContainsKey("currentPassword"));
    }

    [Fact]
    public async Task The_accounts_are_read_from_the_users_endpoint()
    {
        var (api, handler) = await MakeAsync(_ => Json(HttpStatusCode.OK,
            "[{\"id\":7,\"email\":\"m@k.hr\",\"displayName\":\"Marko\",\"roles\":[\"trainer\"],\"members\":[],\"isActive\":true,\"isSelf\":false,\"canManage\":true}]"));

        var accounts = await api.GetAccountsAsync();

        Assert.Equal("/api/users", handler.Seen.Single().Path);
        var account = accounts.Single();
        Assert.Equal(7, account.Id);
        Assert.Equal("trainer", account.Roles[0]);
        Assert.True(account.CanManage);
    }

    [Fact]
    public async Task Reset_deactivate_and_activate_post_to_the_account()
    {
        var (api, handler) = await MakeAsync(r => r.RequestUri!.AbsolutePath.EndsWith("reset-password")
            ? Json(HttpStatusCode.OK, "{\"temporaryPassword\":\"Abcd2345Efgh6789\"}")
            : new HttpResponseMessage(HttpStatusCode.NoContent));

        var reset = await api.ResetPasswordAsync(7);
        await api.DeactivateAccountAsync(7);
        await api.ActivateAccountAsync(7);

        Assert.Equal("Abcd2345Efgh6789", reset.TemporaryPassword);
        Assert.Equal(new[] { "/api/users/7/reset-password", "/api/users/7/deactivate", "/api/users/7/activate" },
            handler.Seen.Select(s => s.Path).ToArray());
        Assert.True(handler.Seen.All(s => s.Method == HttpMethod.Post));
    }

    [Fact]
    public async Task Invitations_are_listed_with_or_without_the_closed_ones_and_revoked_by_id()
    {
        var (api, handler) = await MakeAsync(r => r.Method == HttpMethod.Delete
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : Json(HttpStatusCode.OK, "[]"));

        await api.GetInvitationsAsync();
        await api.GetInvitationsAsync(includeClosed: true);
        await api.RevokeInvitationAsync(3);

        Assert.Equal("/api/invitations?includeClosed=false", handler.Seen[0].Path);
        Assert.Equal("/api/invitations?includeClosed=true", handler.Seen[1].Path);
        Assert.Equal(HttpMethod.Delete, handler.Seen[2].Method);
        Assert.Equal("/api/invitations/3", handler.Seen[2].Path);
    }
}
