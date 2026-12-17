using System.Net;
using System.Text;
using System.Text.Json;
using UfcX.Client;

namespace UfcX.Tests;

public class GroupTextsTests
{
    private static GroupSummary G(long id, string name, bool active = true, string sport = "Boks") => new(id, name, 1, sport, active);
    private static GroupMemberInfo GM(long id, string name, DateOnly? left = null) => new(id, name, new DateOnly(2026, 1, 5), left);
    private static TrainerInfo T(long id, string name, string email = "t@example.test") => new(id, name, email);
    private static MemberSummary M(long id, string name, DateOnly? left = null) => new(id, name, null, new DateOnly(2024, 1, 1), left, null);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_name_is_required(string? name) => Assert.NotNull(GroupTexts.ValidateName(name));

    [Fact]
    public void A_name_may_be_at_most_100_characters_after_trimming()
    {
        Assert.Null(GroupTexts.ValidateName(new string('a', 100)));
        Assert.Null(GroupTexts.ValidateName("  " + new string('a', 100) + "  "));
        Assert.NotNull(GroupTexts.ValidateName(new string('a', 101)));
        Assert.Null(GroupTexts.ValidateName("Boks početnici"));
    }

    [Fact]
    public void Active_groups_come_first_then_by_name()
    {
        var sorted = GroupTexts.Sort([G(1, "Zeta"), G(2, "alfa", active: false), G(3, "Beta"), G(4, "Alfa")]);
        Assert.Equal([4L, 3L, 1L, 2L], sorted.Select(g => g.Id).ToList());
    }

    [Fact]
    public void The_subtitle_marks_an_inactive_group()
    {
        Assert.Equal("Boks", GroupTexts.Subtitle(G(1, "A")));
        Assert.Equal("Boks · neaktivna", GroupTexts.Subtitle(G(1, "A", active: false)));
    }

    [Fact]
    public void Only_current_members_are_listed_by_name()
    {
        var list = GroupTexts.CurrentMembers([GM(1, "Marko"), GM(2, "ana"), GM(3, "Ivo", left: new DateOnly(2026, 2, 1))]);
        Assert.Equal([2L, 1L], list.Select(m => m.MemberId).ToList());
    }

    [Fact]
    public void A_member_line_says_since_when()
    {
        Assert.Equal("u grupi od 05.01.2026.", GroupTexts.MemberLine(GM(1, "Marko")));
    }

    [Fact]
    public void A_trainer_line_falls_back_to_the_email()
    {
        Assert.Equal("Ana (ana@example.test)", GroupTexts.TrainerLine(T(1, "Ana", "ana@example.test")));
        Assert.Equal("ana@example.test", GroupTexts.TrainerLine(T(1, " ", "ana@example.test")));
    }

    [Fact]
    public void Trainers_already_in_the_group_are_not_offered()
    {
        var all = new List<TrainerInfo> { T(1, "Zoran"), T(2, "Ana"), T(3, "Bruno") };
        var offered = GroupTexts.AvailableTrainers(all, [T(3, "Bruno")]);
        Assert.Equal([2L, 1L], offered.Select(t => t.UserId).ToList());
    }

    [Fact]
    public void Members_who_left_the_club_or_are_in_the_group_are_not_offered()
    {
        var all = new List<MemberSummary> { M(1, "Marko"), M(2, "Ana"), M(3, "Ivo", left: new DateOnly(2026, 1, 1)), M(4, "Petra") };
        var offered = GroupTexts.AvailableMembers(all, [GM(1, "Marko")]);
        Assert.Equal([2L, 4L], offered.Select(m => m.Id).ToList());
    }

    [Fact]
    public void A_member_who_left_the_group_can_be_offered_again()
    {
        var all = new List<MemberSummary> { M(1, "Marko") };
        var offered = GroupTexts.AvailableMembers(all, [GM(1, "Marko", left: new DateOnly(2026, 2, 1))]);
        Assert.Equal(1, offered.Count);
    }
}

public class StaffGroupsApiTests
{
    private sealed class Handler(Func<string> json) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method, request.RequestUri!.PathAndQuery, body));
            var text = json();
            return text == "" ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static ApiClient Client(Handler handler)
    {
        var store = new InMemoryTokenStore();
        store.SaveAsync(new Session("t", DateTimeOffset.UtcNow.AddHours(1))).GetAwaiter().GetResult();
        return new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://server.invalid/") }, store);
    }

    [Fact]
    public async Task A_sport_is_posted_by_name()
    {
        var handler = new Handler(() => """{"id":4,"name":"Judo","isActive":true}""");
        var sport = await Client(handler).CreateSportAsync("Judo");

        Assert.Equal(4, sport.Id);
        Assert.Equal(HttpMethod.Post, handler.Calls[0].Method);
        Assert.Equal("/api/sports", handler.Calls[0].Url);
        using var body = JsonDocument.Parse(handler.Calls[0].Body!);
        Assert.Equal("Judo", body.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_group_is_posted_with_its_sport()
    {
        var handler = new Handler(() => """{"id":8,"name":"Početnici","sportId":4,"sportName":"Judo","isActive":true}""");
        var group = await Client(handler).CreateGroupAsync(4, "Početnici");

        Assert.Equal("Judo", group.SportName);
        Assert.Equal("/api/groups", handler.Calls[0].Url);
        using var body = JsonDocument.Parse(handler.Calls[0].Body!);
        Assert.Equal(4, body.RootElement.GetProperty("sportId").GetInt64());
        Assert.Equal("Početnici", body.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Members_and_trainers_of_a_group_are_read()
    {
        var calls = 0;
        var handler = new Handler(() => calls++ == 0
            ? """[{"memberId":1,"fullName":"Ana Anić","joinedOn":"2026-01-05","leftOn":null}]"""
            : """[{"userId":3,"displayName":"Trener","email":"t@example.test"}]""");
        var client = Client(handler);

        var members = await client.GetGroupMembersAsync(8);
        var trainers = await client.GetGroupTrainersAsync(8);

        Assert.Equal("/api/groups/8/members", handler.Calls[0].Url);
        Assert.Equal(new DateOnly(2026, 1, 5), members[0].JoinedOn);
        Assert.Null(members[0].LeftOn);
        Assert.Equal("/api/groups/8/trainers", handler.Calls[1].Url);
        Assert.Equal(3, trainers[0].UserId);
    }

    [Fact]
    public async Task All_trainers_of_the_club_are_read()
    {
        var handler = new Handler(() => """[{"userId":3,"displayName":"Trener","email":"t@example.test"}]""");
        await Client(handler).GetTrainersAsync();
        Assert.Equal("/api/trainers", handler.Calls[0].Url);
    }

    [Fact]
    public async Task A_trainer_is_assigned_with_put_and_removed_with_delete()
    {
        var handler = new Handler(() => "");
        var client = Client(handler);

        await client.AddGroupTrainerAsync(8, 3);
        await client.RemoveGroupTrainerAsync(8, 3);

        Assert.Equal(HttpMethod.Put, handler.Calls[0].Method);
        Assert.Equal("/api/groups/8/trainers/3", handler.Calls[0].Url);
        Assert.Equal(HttpMethod.Delete, handler.Calls[1].Method);
        Assert.Equal("/api/groups/8/trainers/3", handler.Calls[1].Url);
    }
}
