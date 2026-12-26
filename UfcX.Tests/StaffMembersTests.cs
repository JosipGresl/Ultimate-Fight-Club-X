using System.Net;
using System.Text;
using UfcX.Client;

namespace UfcX.Tests;

public class MemberRulesTests
{
    private static readonly DateOnly Today = new(2026, 6, 10);

    private static MemberSummary M(string name, DateOnly? left = null, string? category = null, DateOnly? dob = null) =>
        new(1, name, dob, new DateOnly(2024, 1, 1), left, category);

    [Theory]
    [InlineData("2000-06-10", 26)]   // birthday is today
    [InlineData("2000-06-11", 25)]   // tomorrow
    [InlineData("2000-06-09", 26)]
    [InlineData("2026-06-10", 0)]
    [InlineData("2024-02-29", 2)]    // leap-day birthday, before 29 Feb 2027 is not reached
    public void Age_counts_whole_years(string dob, int expected) =>
        Assert.Equal(expected, MemberRules.Age(DateOnly.Parse(dob), Today));

    [Fact]
    public void Age_is_unknown_without_a_date_or_for_a_date_in_the_future()
    {
        Assert.Null(MemberRules.Age(null, Today));
        Assert.Null(MemberRules.Age(Today.AddDays(1), Today));
    }

    [Fact]
    public void A_row_shows_category_and_age()
    {
        Assert.Equal("Redovni član · 26 god.", MemberRules.Subtitle(M("A", category: "Redovni član", dob: new DateOnly(2000, 1, 1)), Today));
        Assert.Equal("Redovni član", MemberRules.Subtitle(M("A", category: " Redovni član "), Today));
        Assert.Equal("26 god.", MemberRules.Subtitle(M("A", dob: new DateOnly(2000, 1, 1)), Today));
        Assert.Equal("", MemberRules.Subtitle(M("A"), Today));
    }

    [Fact]
    public void A_row_of_a_former_member_says_when_they_left()
    {
        Assert.Equal("Bivši član (do 01.03.2026.)", MemberRules.Subtitle(M("A", left: new DateOnly(2026, 3, 1), category: "Redovni član"), Today));
    }

    [Fact]
    public void Standing_tells_active_from_former()
    {
        Assert.Equal("Aktivan član od 05.01.2025.", MemberRules.Standing(new DateOnly(2025, 1, 5), null));
        Assert.Equal("Bivši član: od 05.01.2025. do 01.03.2026.", MemberRules.Standing(new DateOnly(2025, 1, 5), new DateOnly(2026, 3, 1)));
    }

    [Theory]
    [InlineData("12345678903", "•••••••8903")]
    [InlineData(null, "—")]
    [InlineData("", "—")]
    [InlineData("1234", "—")]
    public void The_oib_is_shown_masked(string? oib, string expected) => Assert.Equal(expected, MemberRules.MaskOib(oib));

    [Fact]
    public void The_list_hides_former_members_unless_asked()
    {
        var all = new[] { M("Ana"), M("Bruno", left: new DateOnly(2026, 1, 1)), M("Cvita") };

        Assert.Equal(["Ana", "Cvita"], MemberRules.Filter(all, "", false).Select(m => m.FullName).ToList());
        Assert.Equal(3, MemberRules.Filter(all, "", true).Count);
    }

    [Fact]
    public void Former_members_come_last_and_the_rest_keeps_its_order()
    {
        var all = new[] { M("Bruno", left: new DateOnly(2026, 1, 1)), M("Ana"), M("Cvita"), M("Dino", left: new DateOnly(2025, 1, 1)) };

        Assert.Equal(["Ana", "Cvita", "Bruno", "Dino"], MemberRules.Filter(all, null, true).Select(m => m.FullName).ToList());
    }

    [Theory]
    [InlineData("ana", 1)]
    [InlineData("  ANA ", 1)]
    [InlineData("an", 3)]
    [InlineData("čović", 1)]
    [InlineData("ČOVIĆ", 1)]
    [InlineData("xyz", 0)]
    public void Search_ignores_case_and_surrounding_spaces_and_handles_croatian_letters(string query, int expected)
    {
        var all = new[] { M("Ana Anić"), M("Ivan Čović"), M("Mario Banić") };

        Assert.Equal(expected, MemberRules.Filter(all, query, true).Count);
    }

    [Fact]
    public void A_valid_form_has_no_error() =>
        Assert.Null(MemberRules.ValidateForm("Ana Anić", new DateOnly(2000, 1, 1), new DateOnly(2024, 1, 1), Today));

    [Theory]
    [InlineData("", "2000-01-01", "2024-01-01")]
    [InlineData("   ", "2000-01-01", "2024-01-01")]
    [InlineData("Ana", "2026-06-10", "2026-06-10")]   // born today
    [InlineData("Ana", "2030-01-01", "2031-01-01")]   // born in the future
    [InlineData("Ana", "2000-01-01", "1999-12-31")]   // joined before birth
    public void A_bad_form_is_refused(string name, string dob, string joined) =>
        Assert.NotNull(MemberRules.ValidateForm(name, DateOnly.Parse(dob), DateOnly.Parse(joined), Today));

    [Fact]
    public void Joining_on_the_birth_date_is_allowed() =>
        Assert.Null(MemberRules.ValidateForm("Ana", new DateOnly(2000, 1, 1), new DateOnly(2000, 1, 1), Today));

    [Fact]
    public void A_refused_form_lists_every_message_once()
    {
        var errors = new Dictionary<string, string[]>
        {
            ["fullName"] = ["Ime je obavezno (najviše 200 znakova)."],
            ["oib"] = ["Neispravan OIB.", "Neispravan OIB."]
        };

        var text = MemberRules.Describe(new ApiException(HttpStatusCode.BadRequest, "Podaci nisu ispravni.", errors));

        Assert.Equal("Ime je obavezno (najviše 200 znakova).\nNeispravan OIB.", text);
    }

    [Fact]
    public void Without_field_messages_the_general_message_is_used() =>
        Assert.Equal("Član je već otišao.", MemberRules.Describe(new ApiException(HttpStatusCode.Conflict, "Član je već otišao.")));

    [Fact]
    public void The_categories_are_the_three_the_club_uses() =>
        Assert.Equal(["Redovni član", "Mlađi član", "Počasni član"], MemberCategories.All.ToList());
}

public class StaffMembersApiTests
{
    private sealed class Handler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request.Method, request.RequestUri!.PathAndQuery, request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<(ApiClient Client, Handler Handler)> SignedInAsync(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        var tokens = new InMemoryTokenStore();
        await tokens.SaveAsync(new Session("tok", DateTimeOffset.UtcNow.AddHours(1)));
        var handler = new Handler(body, status);
        return (new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, tokens), handler);
    }

    private const string DetailJson = """{"id":7,"fullName":"Ana Anić","dateOfBirth":"2000-01-01","joinedOn":"2024-01-01","leftOn":null,"membershipCategory":"Redovni član","oib":null}""";

    [Fact]
    public async Task The_member_list_asks_for_former_members_too_by_default()
    {
        var (client, handler) = await SignedInAsync("""[{"id":7,"fullName":"Ana Anić","dateOfBirth":null,"joinedOn":"2024-01-01","leftOn":null,"membershipCategory":null}]""");

        var list = await client.GetMembersAsync();
        await client.GetMembersAsync(includeLeft: false);

        Assert.Equal("/api/members?includeLeft=true", handler.Seen[0].Path);
        Assert.Equal("/api/members", handler.Seen[1].Path);
        Assert.Equal("Ana Anić", list[0].FullName);
        Assert.Null(list[0].DateOfBirth);
    }

    [Fact]
    public async Task A_member_is_read_with_the_oib_when_the_server_sends_it()
    {
        var (client, handler) = await SignedInAsync(DetailJson.Replace("\"oib\":null", "\"oib\":\"12345678903\""));

        var member = await client.GetMemberAsync(7);

        Assert.Equal("/api/members/7", handler.Seen[0].Path);
        Assert.Equal("12345678903", member.Oib);
        Assert.Equal(new DateOnly(2000, 1, 1), member.DateOfBirth);
    }

    [Fact]
    public async Task Creating_posts_camel_case_json_and_updating_puts_to_the_members_address()
    {
        var (client, handler) = await SignedInAsync(DetailJson, HttpStatusCode.OK);
        var request = new SaveMemberRequest("Ana Anić", new DateOnly(2000, 1, 1), "12345678903", new DateOnly(2024, 1, 1), "Redovni član");

        await client.CreateMemberAsync(request);
        await client.UpdateMemberAsync(7, request);

        Assert.Equal(HttpMethod.Post, handler.Seen[0].Method);
        Assert.Equal("/api/members", handler.Seen[0].Path);
        // JSON may write "ć" as \u0107; what matters is what the server reads back
        using var body = System.Text.Json.JsonDocument.Parse(handler.Seen[0].Body!);
        var root = body.RootElement;
        Assert.Equal("Ana Anić", root.GetProperty("fullName").GetString());
        Assert.Equal("2000-01-01", root.GetProperty("dateOfBirth").GetString());
        Assert.Equal("12345678903", root.GetProperty("oib").GetString());
        Assert.Equal("2024-01-01", root.GetProperty("joinedOn").GetString());
        Assert.Equal("Redovni član", root.GetProperty("membershipCategory").GetString());
        Assert.Equal(HttpMethod.Put, handler.Seen[1].Method);
        Assert.Equal("/api/members/7", handler.Seen[1].Path);
    }

    [Fact]
    public async Task Ending_a_membership_and_group_changes_use_the_routes_the_api_has()
    {
        var (client, handler) = await SignedInAsync("{}");

        await client.EndMembershipAsync(7);
        await client.JoinGroupAsync(3, 7);
        await client.LeaveGroupAsync(3, 7);

        Assert.Equal("/api/members/7/leave", handler.Seen[0].Path);
        Assert.Equal("""{"leftOn":null}""", handler.Seen[0].Body);
        Assert.Equal("/api/groups/3/members", handler.Seen[1].Path);
        Assert.Equal("""{"memberId":7,"joinedOn":null}""", handler.Seen[1].Body);
        Assert.Equal("/api/groups/3/members/7/leave", handler.Seen[2].Path);
        foreach (var seen in handler.Seen) Assert.Equal(HttpMethod.Post, seen.Method);
    }

    [Fact]
    public async Task Groups_and_the_groups_of_a_member_are_read()
    {
        var (client, handler) = await SignedInAsync("""[{"groupId":3,"groupName":"BJJ","sportName":"Brazilski jiu-jitsu","joinedOn":"2026-05-01","leftOn":null}]""");

        var list = await client.GetMemberGroupsAsync(7);

        Assert.Equal("/api/members/7/groups", handler.Seen[0].Path);
        Assert.Equal("BJJ", list[0].GroupName);
        Assert.Equal(new DateOnly(2026, 5, 1), list[0].JoinedOn);
    }

    [Fact]
    public void A_category_that_is_not_on_the_list_stays_a_choice()
    {
        Assert.Equal(MemberCategories.All, MemberCategories.Including(null));
        Assert.Equal(MemberCategories.All, MemberCategories.Including("Redovni član"));
        Assert.Equal("Regular", MemberCategories.Including("Regular")[^1]);
        Assert.Equal(MemberCategories.All.Count + 1, MemberCategories.Including("Regular").Count);
    }
}
