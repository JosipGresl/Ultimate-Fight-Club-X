using System.Net;
using System.Text;
using UfcX.Client;
using UfcX.Core.Auth;

namespace UfcX.Tests;

public class RefreshRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact] public void An_unused_token_is_accepted_until_it_expires()
    {
        Assert.Equal(RefreshOutcome.Accept, RefreshRules.Check(Now, Now.AddSeconds(1), null));
        Assert.Equal(RefreshOutcome.Refuse, RefreshRules.Check(Now, Now, null));
    }

    [Fact] public void A_used_token_is_a_retry_for_a_minute_and_theft_after_that()
    {
        Assert.Equal(RefreshOutcome.Accept, RefreshRules.Check(Now, Now.AddDays(1), Now.AddSeconds(-60)));
        Assert.Equal(RefreshOutcome.Stolen, RefreshRules.Check(Now, Now.AddDays(1), Now.AddSeconds(-61)));
    }

    [Fact] public void Tokens_are_long_random_and_hashed()
    {
        var (a, hash) = OpaqueTokens.Generate();
        Assert.Equal(43, a.Length);
        Assert.Equal(64, hash.Length);
        Assert.False(a == OpaqueTokens.Generate().Token);
    }
}

public class ApiClientRefreshTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A small server that knows one good access token and one good refresh token.</summary>
    private sealed class Server(Clock clock) : HttpMessageHandler
    {
        public string Access = "a1";
        public string Refresh = "r1";
        public bool Down;
        public int Refreshes;
        public List<string> Seen { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(5, ct);
            if (Down) throw new HttpRequestException("down");
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (Seen) { Seen.Add(path); Bodies.Add(body); }
            if (path == "/api/auth/refresh")
            {
                if (!body.Contains($"\"{Refresh}\"")) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                Refreshes++;
                Access = $"a{Refreshes + 1}";
                Refresh = $"r{Refreshes + 1}";
                return Json(Login());
            }
            if (path == "/api/me/password") { Access = "p1"; Refresh = "pr1"; return Json(Login()); }
            if (path == "/api/auth/logout") return new HttpResponseMessage(HttpStatusCode.NoContent);
            return request.Headers.Authorization?.Parameter == Access ? Json("[]") : new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        private string Login() =>
            "{\"accessToken\":\"" + Access + "\",\"expiresAt\":\"" + clock.Now.AddMinutes(30).ToString("O") + "\",\"refreshToken\":\"" + Refresh +
            "\",\"user\":{\"id\":7,\"email\":\"a@b.test\",\"displayName\":\"Ana\",\"clubId\":1,\"roles\":[\"member\"]}}";

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private sealed record Rig(ApiClient Api, Server Server, InMemoryTokenStore Tokens, Clock Clock, List<string> Expired);

    private static async Task<Rig> NewAsync(string? refresh = "r1")
    {
        var clock = new Clock();
        var server = new Server(clock);
        var tokens = new InMemoryTokenStore();
        await tokens.SaveAsync(new Session("a1", Start.AddMinutes(30), refresh));
        var api = new ApiClient(new HttpClient(server) { BaseAddress = new Uri("https://api.test/") }, tokens, clock);
        var expired = new List<string>();
        api.SessionExpired += () => expired.Add("x");
        return new Rig(api, server, tokens, clock, expired);
    }

    [Fact]
    public async Task An_expired_token_is_renewed_without_asking_the_person()
    {
        var rig = await NewAsync();
        rig.Clock.Now = Start.AddHours(5);

        Assert.True(await rig.Api.IsSignedInAsync());
        await rig.Api.GetNotificationsAsync();

        Assert.Equal(new[] { "/api/auth/refresh", "/api/notifications" }, rig.Server.Seen.ToArray());
        Assert.Equal("r2", (await rig.Tokens.LoadAsync())!.RefreshToken);
        Assert.Equal(0, rig.Expired.Count);
    }

    [Fact]
    public async Task Several_calls_at_once_renew_only_once()
    {
        var rig = await NewAsync();
        rig.Clock.Now = Start.AddHours(5);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => rig.Api.GetNotificationsAsync()));

        Assert.Equal(1, rig.Server.Refreshes);
        Assert.Equal(0, rig.Expired.Count);
    }

    [Fact]
    public async Task A_token_the_server_refuses_early_is_renewed_and_the_call_repeated_with_its_body()
    {
        var rig = await NewAsync();
        rig.Server.Access = "changed-on-the-server";

        await rig.Api.PostAsync("api/things", new { Name = "x" });

        Assert.Equal(new[] { "/api/things", "/api/auth/refresh", "/api/things" }, rig.Server.Seen.ToArray());
        Assert.Equal(rig.Server.Bodies[0], rig.Server.Bodies[2]);
        Assert.Contains("x", rig.Server.Bodies[2]);
    }

    [Fact]
    public async Task An_upload_is_also_repeated_whole()
    {
        var rig = await NewAsync();
        rig.Server.Access = "changed-on-the-server";

        await rig.Api.UploadAsync<List<int>>("api/files", "scan.jpg", "image/jpeg", [1, 2, 3], new Dictionary<string, string> { ["kind"] = "member" });

        Assert.Contains("kind", rig.Server.Bodies[2]);
        Assert.Contains("scan.jpg", rig.Server.Bodies[2]);
    }

    [Fact]
    public async Task When_the_refresh_token_is_refused_the_person_signs_in_again()
    {
        var rig = await NewAsync(refresh: "stolen-or-old");
        rig.Clock.Now = Start.AddHours(5);

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Api.GetNotificationsAsync());

        Assert.True(error.IsUnauthorized);
        Assert.Equal(1, rig.Expired.Count);
        Assert.Null(await rig.Tokens.LoadAsync());
    }

    [Fact]
    public async Task Without_a_connection_the_sign_in_is_kept_for_later()
    {
        var rig = await NewAsync();
        rig.Clock.Now = Start.AddHours(5);
        rig.Server.Down = true;

        var error = await Assert.ThrowsAsync<ApiException>(() => rig.Api.GetNotificationsAsync());

        Assert.True(error.IsNotReachable);
        Assert.Equal("r1", (await rig.Tokens.LoadAsync())!.RefreshToken);
        Assert.Equal(0, rig.Expired.Count);
    }

    [Fact]
    public async Task Changing_the_password_keeps_the_new_tokens()
    {
        var rig = await NewAsync();

        await rig.Api.ChangePasswordAsync("old", "new");

        Assert.Equal("p1", (await rig.Tokens.LoadAsync())!.AccessToken);
        Assert.Equal("pr1", (await rig.Tokens.LoadAsync())!.RefreshToken);
    }

    [Fact]
    public async Task Signing_out_tells_the_server_and_works_without_a_connection()
    {
        var rig = await NewAsync();
        await rig.Api.LogoutAsync();
        Assert.Equal("/api/auth/logout", rig.Server.Seen.Single());
        Assert.Null(await rig.Tokens.LoadAsync());

        var offline = await NewAsync();
        offline.Server.Down = true;
        await offline.Api.LogoutAsync();
        Assert.Null(await offline.Tokens.LoadAsync());
    }
}
