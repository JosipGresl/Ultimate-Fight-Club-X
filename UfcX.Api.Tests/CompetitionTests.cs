using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Competitions;
using UfcX.Api.Domain;
using UfcX.Api.Reminders;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Every test works in its own new club, so lists and notices cannot get mixed up.</summary>
[Collection(ApiCollection.Name)]
public class CompetitionTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private sealed record Club1(long ClubId, long SportId, long GroupId, long MemberId, HttpClient Admin);

    /// <summary>A new club with an admin, one sport and group, and one member who trains in that group.</summary>
    private async Task<Club1> NewClubAsync(string memberName = "Ana Horvat")
    {
        var (clubId, sportId, groupId, memberId) = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();

            var sport = new Sport { ClubId = club.Id, Name = $"Sport {Guid.NewGuid():N}" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();

            var group = new TrainingGroup { ClubId = club.Id, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
            var member = new Member { ClubId = club.Id, FullName = memberName, DateOfBirth = new DateOnly(1995, 5, 5), JoinedOn = Today.AddMonths(-6) };
            db.TrainingGroups.Add(group);
            db.Members.Add(member);
            await db.SaveChangesAsync();

            db.GroupMemberships.Add(new GroupMembership { ClubId = club.Id, GroupId = group.Id, MemberId = member.Id, JoinedOn = Today.AddMonths(-3) });
            await db.SaveChangesAsync();
            return (club.Id, sport.Id, group.Id, member.Id);
        });

        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        return new Club1(clubId, sportId, groupId, memberId, await SignInAsync(email));
    }

    private async Task<HttpClient> AddTrainerAsync(Club1 c, bool inGroup = true)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Trainer, c.ClubId);
        if (inGroup)
            await fixture.WithDbAsync(async db =>
            {
                db.GroupTrainers.Add(new GroupTrainer { ClubId = c.ClubId, GroupId = c.GroupId, UserId = userId });
                await db.SaveChangesAsync();
            });
        return await SignInAsync(email);
    }

    private async Task<(long UserId, HttpClient Client)> AddMemberAccountAsync(Club1 c, long? memberId = null)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Member, c.ClubId);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = c.ClubId, MemberId = memberId ?? c.MemberId, UserId = userId, AccessAs = ClubRoles.Member });
            await db.SaveChangesAsync();
        });
        return (userId, await SignInAsync(email));
    }

    /// <summary>A second member of the club, in a group of another sport and with no trainer of ours.</summary>
    private Task<long> AddOtherMemberAsync(Club1 c) => fixture.WithDbAsync(async db =>
    {
        var sport = new Sport { ClubId = c.ClubId, Name = $"Sport {Guid.NewGuid():N}" };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();
        var group = new TrainingGroup { ClubId = c.ClubId, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
        var member = new Member { ClubId = c.ClubId, FullName = "Marko Kovač", DateOfBirth = new DateOnly(1990, 1, 1), JoinedOn = Today.AddMonths(-6) };
        db.TrainingGroups.Add(group);
        db.Members.Add(member);
        await db.SaveChangesAsync();
        db.GroupMemberships.Add(new GroupMembership { ClubId = c.ClubId, GroupId = group.Id, MemberId = member.Id, JoinedOn = Today.AddMonths(-3) });
        await db.SaveChangesAsync();
        return member.Id;
    });

    private static SaveCompetitionRequest Request(string name = "Državno prvenstvo", int startsIn = 30, long? sportId = null, string? url = "https://smoothcomp.com/en/event/1") =>
        new(name, "Zagreb", Today.AddDays(startsIn), null, Today.AddDays(startsIn - 10), "Opis", url, sportId);

    private static async Task<CompetitionInfo> CreateAsync(HttpClient client, SaveCompetitionRequest request)
    {
        var response = await client.PostAsJsonAsync("/api/competitions", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CompetitionInfo>())!;
    }

    private static async Task<List<CompetitionInfo>> ListAsync(HttpClient client, string query = "")
    {
        var response = await client.GetAsync("/api/competitions" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<CompetitionInfo>>())!;
    }

    private static async Task<List<NotificationInfo>> NotificationsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<NotificationInfo>>("/api/notifications"))!;

    // ---------- creating and showing competitions

    [Fact]
    public async Task Admin_creates_a_competition_that_starts_unpublished()
    {
        var club = await NewClubAsync();

        var created = await CreateAsync(club.Admin, Request());

        Assert.False(created.IsPublished);
        Assert.Equal("RegistrationOpen", created.Phase);
        Assert.Equal("https://smoothcomp.com/en/event/1", created.ExternalUrl);
    }

    [Fact]
    public async Task A_trainer_can_create_a_competition_but_a_member_cannot()
    {
        var club = await NewClubAsync();
        var trainer = await AddTrainerAsync(club);
        var (_, member) = await AddMemberAccountAsync(club);

        Assert.Equal(HttpStatusCode.Created, (await trainer.PostAsJsonAsync("/api/competitions", Request())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/competitions", Request())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().PostAsJsonAsync("/api/competitions", Request())).StatusCode);
    }

    [Fact]
    public async Task A_bad_link_or_dates_are_refused_with_a_message_per_field()
    {
        var club = await NewClubAsync();
        var bad = new SaveCompetitionRequest("", null, Today.AddDays(10), Today.AddDays(5), Today.AddDays(20), null, "javascript:alert(1)", null);

        var response = await club.Admin.PostAsJsonAsync("/api/competitions", bad);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("name", body);
        Assert.Contains("endsOn", body);
        Assert.Contains("registrationDeadline", body);
        Assert.Contains("externalUrl", body);
    }

    [Fact]
    public async Task A_sport_of_another_club_is_refused()
    {
        var a = await NewClubAsync();
        var b = await NewClubAsync();

        var response = await a.Admin.PostAsJsonAsync("/api/competitions", Request(sportId: b.SportId));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_member_sees_only_published_competitions()
    {
        var club = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(club);
        var hidden = await CreateAsync(club.Admin, Request("Skriveno"));
        var shown = await CreateAsync(club.Admin, Request("Objavljeno"));
        Assert.Equal(HttpStatusCode.OK, (await club.Admin.PostAsync($"/api/competitions/{shown.Id}/publish", null)).StatusCode);

        var seenByMember = await ListAsync(member);
        var seenByAdmin = await ListAsync(club.Admin);

        Assert.Equal("Objavljeno", Assert.Single(seenByMember).Name);
        Assert.Equal(2, seenByAdmin.Count);
        // an unpublished one looks like it does not exist
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/competitions/{hidden.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"/api/competitions/{shown.Id}")).StatusCode);
    }

    [Fact]
    public async Task Past_competitions_are_hidden_unless_asked_for()
    {
        var club = await NewClubAsync();
        await CreateAsync(club.Admin, Request("Prošlo", startsIn: -20));
        await CreateAsync(club.Admin, Request("Buduće", startsIn: 20));

        Assert.Equal("Buduće", Assert.Single(await ListAsync(club.Admin)).Name);
        Assert.Equal(2, (await ListAsync(club.Admin, "?includePast=true")).Count);
    }

    [Fact]
    public async Task Competitions_of_another_club_are_not_visible()
    {
        var a = await NewClubAsync();
        var b = await NewClubAsync();
        var created = await CreateAsync(a.Admin, Request());

        Assert.Empty(await ListAsync(b.Admin));
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.GetAsync($"/api/competitions/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.PutAsJsonAsync($"/api/competitions/{created.Id}", Request("Tuđe"))).StatusCode);
    }

    [Fact]
    public async Task A_competition_can_be_edited()
    {
        var club = await NewClubAsync();
        var created = await CreateAsync(club.Admin, Request("Staro ime"));

        var response = await club.Admin.PutAsJsonAsync($"/api/competitions/{created.Id}", Request("Novo ime"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Novo ime", (await response.Content.ReadFromJsonAsync<CompetitionInfo>())!.Name);
    }

    // ---------- publishing

    [Fact]
    public async Task Publishing_notifies_members_once_even_if_called_twice()
    {
        var club = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(club);
        var created = await CreateAsync(club.Admin, Request("Državno prvenstvo"));

        await club.Admin.PostAsync($"/api/competitions/{created.Id}/publish", null);
        await club.Admin.PostAsync($"/api/competitions/{created.Id}/publish", null);

        var notice = Assert.Single(await NotificationsAsync(member));
        Assert.Equal("competition_published", notice.Type);
        Assert.Contains("Državno prvenstvo", notice.Body);
    }

    [Fact]
    public async Task A_competition_for_one_sport_notifies_only_members_of_that_sport()
    {
        var club = await NewClubAsync();
        var (_, mine) = await AddMemberAccountAsync(club);
        var otherMember = await AddOtherMemberAsync(club);
        var (_, other) = await AddMemberAccountAsync(club, otherMember);
        var created = await CreateAsync(club.Admin, Request(sportId: club.SportId));

        await club.Admin.PostAsync($"/api/competitions/{created.Id}/publish", null);

        Assert.Single(await NotificationsAsync(mine));
        Assert.Empty(await NotificationsAsync(other));
    }

    [Fact]
    public async Task A_member_cannot_publish()
    {
        var club = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(club);
        var created = await CreateAsync(club.Admin, Request());

        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync($"/api/competitions/{created.Id}/publish", null)).StatusCode);
    }

    // ---------- entries

    private static Task<HttpResponseMessage> AddEntryAsync(HttpClient client, long competitionId, long memberId, string? category = "-80 kg") =>
        client.PostAsJsonAsync($"/api/competitions/{competitionId}/entries", new AddEntryRequest(memberId, category));

    [Fact]
    public async Task A_trainer_enters_a_member_of_their_group_and_an_admin_any_member()
    {
        var club = await NewClubAsync();
        var trainer = await AddTrainerAsync(club);
        var other = await AddOtherMemberAsync(club);
        var competition = await CreateAsync(club.Admin, Request());

        var own = await AddEntryAsync(trainer, competition.Id, club.MemberId);
        var outside = await AddEntryAsync(trainer, competition.Id, other);        // not in the trainer's group
        var byAdmin = await AddEntryAsync(club.Admin, competition.Id, other);

        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        Assert.Equal("registered", (await own.Content.ReadFromJsonAsync<EntryInfo>())!.Status);
        Assert.Equal(HttpStatusCode.NotFound, outside.StatusCode);
        Assert.Equal(HttpStatusCode.Created, byAdmin.StatusCode);
    }

    [Fact]
    public async Task The_same_member_cannot_be_entered_twice_and_a_member_cannot_enter_anyone()
    {
        var club = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(club);
        var competition = await CreateAsync(club.Admin, Request());

        Assert.Equal(HttpStatusCode.Created, (await AddEntryAsync(club.Admin, competition.Id, club.MemberId)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AddEntryAsync(club.Admin, competition.Id, club.MemberId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AddEntryAsync(member, competition.Id, club.MemberId)).StatusCode);
    }

    [Fact]
    public async Task A_member_who_left_the_club_cannot_be_entered()
    {
        var club = await NewClubAsync();
        var competition = await CreateAsync(club.Admin, Request());
        await fixture.WithDbAsync(async db =>
        {
            (await db.Members.SingleAsync(m => m.Id == club.MemberId)).LeftOn = Today.AddDays(-1);
            await db.SaveChangesAsync();
        });

        Assert.Equal(HttpStatusCode.Conflict, (await AddEntryAsync(club.Admin, competition.Id, club.MemberId)).StatusCode);
    }

    [Fact]
    public async Task A_result_is_recorded_after_the_competition_began()
    {
        var club = await NewClubAsync();
        var competition = await CreateAsync(club.Admin, Request(startsIn: -3));
        await AddEntryAsync(club.Admin, competition.Id, club.MemberId);

        var response = await club.Admin.PutAsJsonAsync(
            $"/api/competitions/{competition.Id}/entries/{club.MemberId}",
            new UpdateEntryRequest("competed", "-80 kg", 3, "Brončana medalja"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = (await response.Content.ReadFromJsonAsync<EntryInfo>())!;
        Assert.Equal("competed", entry.Status);
        Assert.Equal((short)3, entry.Placement);
        Assert.Equal("Brončana medalja", entry.ResultNote);
    }

    [Fact]
    public async Task A_result_before_the_competition_or_for_someone_who_did_not_compete_is_refused()
    {
        var club = await NewClubAsync();
        var future = await CreateAsync(club.Admin, Request(startsIn: 30));
        var past = await CreateAsync(club.Admin, Request(startsIn: -3));
        await AddEntryAsync(club.Admin, future.Id, club.MemberId);
        await AddEntryAsync(club.Admin, past.Id, club.MemberId);

        var tooEarly = await club.Admin.PutAsJsonAsync($"/api/competitions/{future.Id}/entries/{club.MemberId}",
            new UpdateEntryRequest("competed", null, 1, null));
        var notCompeted = await club.Admin.PutAsJsonAsync($"/api/competitions/{past.Id}/entries/{club.MemberId}",
            new UpdateEntryRequest("registered", null, 1, null));
        var badPlacement = await club.Admin.PutAsJsonAsync($"/api/competitions/{past.Id}/entries/{club.MemberId}",
            new UpdateEntryRequest("competed", null, 0, null));

        Assert.Equal(HttpStatusCode.BadRequest, tooEarly.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notCompeted.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badPlacement.StatusCode);
    }

    [Fact]
    public async Task Updating_an_entry_that_does_not_exist_is_not_found()
    {
        var club = await NewClubAsync();
        var competition = await CreateAsync(club.Admin, Request());

        var response = await club.Admin.PutAsJsonAsync($"/api/competitions/{competition.Id}/entries/{club.MemberId}",
            new UpdateEntryRequest("registered", null, null, null));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Entries_are_listed_only_for_members_the_person_may_see()
    {
        var club = await NewClubAsync();
        var trainer = await AddTrainerAsync(club);
        var (_, member) = await AddMemberAccountAsync(club);
        var other = await AddOtherMemberAsync(club);
        var competition = await CreateAsync(club.Admin, Request());
        await club.Admin.PostAsync($"/api/competitions/{competition.Id}/publish", null);
        await AddEntryAsync(club.Admin, competition.Id, club.MemberId);
        await AddEntryAsync(club.Admin, competition.Id, other);

        var url = $"/api/competitions/{competition.Id}/entries";
        var byAdmin = await club.Admin.GetFromJsonAsync<List<EntryInfo>>(url);
        var byTrainer = await trainer.GetFromJsonAsync<List<EntryInfo>>(url);
        var byMember = await member.GetFromJsonAsync<List<EntryInfo>>(url);

        Assert.Equal(2, byAdmin!.Count);
        Assert.Equal("Ana Horvat", Assert.Single(byTrainer!).MemberName);
        Assert.Equal("Ana Horvat", Assert.Single(byMember!).MemberName);
    }

    // ---------- a member's history

    [Fact]
    public async Task A_member_sees_their_own_published_results_and_nobody_elses()
    {
        var club = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(club);
        var other = await AddOtherMemberAsync(club);
        var published = await CreateAsync(club.Admin, Request("Objavljeno", startsIn: -3));
        var hidden = await CreateAsync(club.Admin, Request("Skriveno", startsIn: -10));
        await club.Admin.PostAsync($"/api/competitions/{published.Id}/publish", null);
        foreach (var c in new[] { published, hidden })
        {
            await AddEntryAsync(club.Admin, c.Id, club.MemberId);
            await club.Admin.PutAsJsonAsync($"/api/competitions/{c.Id}/entries/{club.MemberId}", new UpdateEntryRequest("competed", null, 2, null));
        }

        var mine = await member.GetFromJsonAsync<List<MemberCompetitionInfo>>($"/api/members/{club.MemberId}/competitions");
        var all = await club.Admin.GetFromJsonAsync<List<MemberCompetitionInfo>>($"/api/members/{club.MemberId}/competitions");

        var line = Assert.Single(mine!);
        Assert.Equal("Objavljeno", line.Name);
        Assert.Equal((short)2, line.Placement);
        Assert.Equal(2, all!.Count);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/members/{other}/competitions")).StatusCode);
    }
}
