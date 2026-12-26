using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class InvitationApprovalTests
{
    private sealed class Handler(string json) : HttpMessageHandler
    {
        public List<string> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private static InvitationInfo Invitation(string state) => new(5, "parent@club.test", "guardian", 3, "Luka", "Tomo",
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(7), null, state);

    private static async Task<(ApiClient Api, Handler Server)> SignedInAsync(string json)
    {
        var server = new Handler(json);
        var tokens = new InMemoryTokenStore();
        await tokens.SaveAsync(new Session("tok", DateTimeOffset.MaxValue));
        return (new ApiClient(new HttpClient(server) { BaseAddress = new Uri("https://api.test/") }, tokens), server);
    }

    [Fact]
    public async Task A_trainers_answer_has_no_code_and_says_it_waits()
    {
        var (api, _) = await SignedInAsync("""{"id":5,"token":null,"expiresAt":"2026-12-29T10:00:00Z","needsApproval":true}""");

        var created = await api.InviteAsync("parent@club.test", "guardian", 3);

        Assert.Null(created.Token);
        Assert.True(created.NeedsApproval);
    }

    [Fact]
    public async Task Approving_posts_to_the_invitation_and_returns_the_code()
    {
        var (api, server) = await SignedInAsync("""{"id":5,"token":"code","expiresAt":"2026-12-29T10:00:00Z","needsApproval":false}""");

        var approved = await api.ApproveInvitationAsync(5);

        Assert.Equal("POST /api/invitations/5/approve", server.Seen.Single());
        Assert.Equal("code", approved.Token);
    }

    [Theory]
    [InlineData(true, "awaiting_approval", true)]
    [InlineData(false, "awaiting_approval", false)]
    [InlineData(true, "pending", false)]
    [InlineData(true, "accepted", false)]
    public void Only_an_admin_approves_and_only_what_waits(bool isAdmin, string state, bool expected) =>
        Assert.Equal(expected, AccountTexts.CanApprove(isAdmin, Invitation(state)));

    [Fact]
    public void The_admin_sees_who_asks_for_which_address_and_member()
    {
        var text = AccountTexts.ApproveConfirm(Invitation("awaiting_approval"));

        Assert.Contains("Tomo", text);
        Assert.Contains("parent@club.test", text);
        Assert.Contains("Luka", text);
        Assert.Equal("Čeka odobrenje administratora", AccountTexts.InvitationState(Invitation("awaiting_approval"), TimeZoneInfo.Utc));
    }
}
