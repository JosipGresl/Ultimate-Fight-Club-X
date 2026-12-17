using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Groups;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Every test works in its own new club.</summary>
[Collection(ApiCollection.Name)]
public class GroupMembershipTests(ApiFixture fixture)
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

    private sealed record Setup(long ClubId, HttpClient Admin, long TrainerId, HttpClient Trainer);

    private async Task<Setup> NewClubAsync()
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var adminEmail = NewEmail();
        var trainerEmail = NewEmail();
        await fixture.AddUserInClubAsync(adminEmail, Password, ClubRoles.Admin, clubId);
        var trainerId = await fixture.AddUserInClubAsync(trainerEmail, Password, ClubRoles.Trainer, clubId);
        return new Setup(clubId, await SignInAsync(adminEmail), trainerId, await SignInAsync(trainerEmail));
    }

    private Task<long> AddMemberAsync(long clubId, string name, DateOnly? leftOn = null) =>
        fixture.WithDbAsync(async db =>
        {
            var member = new Member
            {
                ClubId = clubId, FullName = name, DateOfBirth = new DateOnly(1995, 5, 5),
                JoinedOn = Today.AddMonths(-6), LeftOn = leftOn
            };
            db.Members.Add(member);
            await db.SaveChangesAsync();
            return member.Id;
        });

    private async Task<long> CreateGroupAsync(Setup s, string? name = null)
    {
        var sportResponse = await s.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest($"Sport {Guid.NewGuid():N}"));
        Assert.Equal(HttpStatusCode.Created, sportResponse.StatusCode);
        var sport = (await sportResponse.Content.ReadFromJsonAsync<SportInfo>())!;

        var groupResponse = await s.Admin.PostAsJsonAsync("/api/groups", new CreateGroupRequest(sport.Id, name ?? $"Group {Guid.NewGuid():N}"));
        Assert.Equal(HttpStatusCode.Created, groupResponse.StatusCode);
        return (await groupResponse.Content.ReadFromJsonAsync<GroupSummary>())!.Id;
    }

    private static Task<HttpResponseMessage> JoinAsync(HttpClient client, long groupId, long memberId, DateOnly? joinedOn = null) =>
        client.PostAsJsonAsync($"/api/groups/{groupId}/members", new JoinGroupRequest(memberId, joinedOn));

    private static Task<HttpResponseMessage> LeaveAsync(HttpClient client, long groupId, long memberId, DateOnly? leftOn = null) =>
        client.PostAsJsonAsync($"/api/groups/{groupId}/members/{memberId}/leave", new LeaveGroupRequest(leftOn));

    private static async Task<List<GroupMemberInfo>> MembersOfAsync(HttpClient client, long groupId, bool includeLeft = false) =>
        (await client.GetFromJsonAsync<List<GroupMemberInfo>>($"/api/groups/{groupId}/members?includeLeft={includeLeft.ToString().ToLower()}"))!;

    // ----- sports -----------------------------------------------------------------------------

    [Fact]
    public async Task An_admin_creates_a_sport_and_sees_it_in_the_list()
    {
        var s = await NewClubAsync();

        var response = await s.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest("  Brazilian jiu-jitsu "));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<SportInfo>())!;
        Assert.Equal("Brazilian jiu-jitsu", created.Name);
        var list = (await s.Admin.GetFromJsonAsync<List<SportInfo>>("/api/sports"))!;
        Assert.Equal(created.Id, Assert.Single(list).Id);
    }

    [Fact]
    public async Task A_sport_name_must_be_given_and_must_not_repeat()
    {
        var s = await NewClubAsync();
        await s.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest("MMA"));

        Assert.Equal(HttpStatusCode.Conflict, (await s.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest("MMA"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest("  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest(new string('a', 101)))).StatusCode);
    }

    [Fact]
    public async Task The_same_sport_name_may_exist_in_another_club_and_sports_are_not_shared()
    {
        var a = await NewClubAsync();
        var b = await NewClubAsync();

        Assert.Equal(HttpStatusCode.Created, (await a.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest("Boxing"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await b.Admin.PostAsJsonAsync("/api/sports", new CreateSportRequest("Boxing"))).StatusCode);

        Assert.Single((await a.Admin.GetFromJsonAsync<List<SportInfo>>("/api/sports"))!);
    }

    [Fact]
    public async Task A_trainer_may_list_sports_but_not_create_them_and_a_member_may_do_neither()
    {
        var s = await NewClubAsync();
        var memberEmail = NewEmail();
        await fixture.AddUserInClubAsync(memberEmail, Password, ClubRoles.Member, s.ClubId);
        var member = await SignInAsync(memberEmail);

        Assert.Equal(HttpStatusCode.OK, (await s.Trainer.GetAsync("/api/sports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Trainer.PostAsJsonAsync("/api/sports", new CreateSportRequest("Judo"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/sports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("/api/sports", new CreateSportRequest("Judo"))).StatusCode);
    }

    [Fact]
    public async Task Without_signing_in_nothing_is_available()
    {
        var anonymous = fixture.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/sports")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/groups/1/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/trainers")).StatusCode);
    }

    // ----- members of a group -----------------------------------------------------------------

    [Fact]
    public async Task An_admin_puts_a_member_into_a_group_from_today_by_default()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");

        var response = await JoinAsync(s.Admin, groupId, memberId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var row = Assert.Single(await MembersOfAsync(s.Admin, groupId));
        Assert.Equal(memberId, row.MemberId);
        Assert.Equal("Ana Anić", row.FullName);
        Assert.Equal(Today, row.JoinedOn);
        Assert.Null(row.LeftOn);
    }

    [Fact]
    public async Task A_member_cannot_be_in_the_same_group_twice()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");
        await JoinAsync(s.Admin, groupId, memberId);

        var again = await JoinAsync(s.Admin, groupId, memberId);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Single(await MembersOfAsync(s.Admin, groupId));
    }

    [Fact]
    public async Task Joining_is_refused_for_a_member_who_does_not_exist_belongs_to_another_club_or_has_left()
    {
        var s = await NewClubAsync();
        var other = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var foreign = await AddMemberAsync(other.ClubId, "Tuđi član");
        var gone = await AddMemberAsync(s.ClubId, "Otišao", leftOn: Today.AddDays(-10));

        Assert.Equal(HttpStatusCode.BadRequest, (await JoinAsync(s.Admin, groupId, 999_999_999)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await JoinAsync(s.Admin, groupId, foreign)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await JoinAsync(s.Admin, groupId, gone)).StatusCode);
        Assert.Empty(await MembersOfAsync(s.Admin, groupId, includeLeft: true));
    }

    [Fact]
    public async Task Joining_with_a_date_in_the_future_is_refused_and_a_past_date_is_kept()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");

        Assert.Equal(HttpStatusCode.BadRequest, (await JoinAsync(s.Admin, groupId, memberId, Today.AddDays(1))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await JoinAsync(s.Admin, groupId, memberId, Today.AddDays(-20))).StatusCode);

        Assert.Equal(Today.AddDays(-20), Assert.Single(await MembersOfAsync(s.Admin, groupId)).JoinedOn);
    }

    [Fact]
    public async Task A_group_of_another_club_looks_like_it_does_not_exist()
    {
        var a = await NewClubAsync();
        var b = await NewClubAsync();
        var groupOfB = await CreateGroupAsync(b);
        var memberOfA = await AddMemberAsync(a.ClubId, "Ana Anić");

        Assert.Equal(HttpStatusCode.NotFound, (await a.Admin.GetAsync($"/api/groups/{groupOfB}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await JoinAsync(a.Admin, groupOfB, memberOfA)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Admin.GetAsync($"/api/groups/{groupOfB}/trainers")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Admin.PutAsync($"/api/groups/{groupOfB}/trainers/{a.TrainerId}", null)).StatusCode);
    }

    [Fact]
    public async Task Leaving_closes_the_membership_and_the_member_can_join_again_later()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");
        await JoinAsync(s.Admin, groupId, memberId, Today.AddDays(-30));

        var leave = await LeaveAsync(s.Admin, groupId, memberId, Today.AddDays(-10));

        Assert.Equal(HttpStatusCode.NoContent, leave.StatusCode);
        Assert.Empty(await MembersOfAsync(s.Admin, groupId));
        var history = Assert.Single(await MembersOfAsync(s.Admin, groupId, includeLeft: true));
        Assert.Equal(Today.AddDays(-10), history.LeftOn);

        Assert.Equal(HttpStatusCode.Created, (await JoinAsync(s.Admin, groupId, memberId)).StatusCode);
        Assert.Single(await MembersOfAsync(s.Admin, groupId));
        Assert.Equal(2, (await MembersOfAsync(s.Admin, groupId, includeLeft: true)).Count);
    }

    [Fact]
    public async Task Leaving_is_refused_when_not_in_the_group_before_joining_or_in_the_future()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");

        Assert.Equal(HttpStatusCode.NotFound, (await LeaveAsync(s.Admin, groupId, memberId)).StatusCode);

        await JoinAsync(s.Admin, groupId, memberId, Today.AddDays(-10));
        Assert.Equal(HttpStatusCode.BadRequest, (await LeaveAsync(s.Admin, groupId, memberId, Today.AddDays(-20))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LeaveAsync(s.Admin, groupId, memberId, Today.AddDays(1))).StatusCode);
        Assert.Single(await MembersOfAsync(s.Admin, groupId));   // still in
    }

    [Fact]
    public async Task A_trainer_cannot_change_who_is_in_a_group()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");
        await s.Admin.PutAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}", null);

        Assert.Equal(HttpStatusCode.Forbidden, (await JoinAsync(s.Trainer, groupId, memberId)).StatusCode);

        await JoinAsync(s.Admin, groupId, memberId);
        Assert.Equal(HttpStatusCode.Forbidden, (await LeaveAsync(s.Trainer, groupId, memberId)).StatusCode);
        Assert.Single(await MembersOfAsync(s.Admin, groupId));
    }

    [Fact]
    public async Task A_trainer_sees_the_members_only_of_groups_they_run()
    {
        var s = await NewClubAsync();
        var mine = await CreateGroupAsync(s);
        var theirs = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");
        await JoinAsync(s.Admin, mine, memberId);

        Assert.Equal(HttpStatusCode.NotFound, (await s.Trainer.GetAsync($"/api/groups/{mine}/members")).StatusCode);

        await s.Admin.PutAsync($"/api/groups/{mine}/trainers/{s.TrainerId}", null);

        Assert.Single(await MembersOfAsync(s.Trainer, mine));
        Assert.Equal(HttpStatusCode.NotFound, (await s.Trainer.GetAsync($"/api/groups/{theirs}/members")).StatusCode);
    }

    // ----- trainers ----------------------------------------------------------------------------

    [Fact]
    public async Task An_admin_lists_the_clubs_trainers_and_nobody_else_may()
    {
        var s = await NewClubAsync();
        var other = await NewClubAsync();

        var trainers = (await s.Admin.GetFromJsonAsync<List<TrainerInfo>>("/api/trainers"))!;

        Assert.Equal(s.TrainerId, Assert.Single(trainers).UserId);   // not the admin, not the other club's trainer
        Assert.DoesNotContain(trainers, t => t.UserId == other.TrainerId);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Trainer.GetAsync("/api/trainers")).StatusCode);
    }

    [Fact]
    public async Task Assigning_a_trainer_can_be_repeated_and_lists_them_once()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);

        Assert.Equal(HttpStatusCode.NoContent, (await s.Admin.PutAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await s.Admin.PutAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}", null)).StatusCode);

        var list = (await s.Admin.GetFromJsonAsync<List<TrainerInfo>>($"/api/groups/{groupId}/trainers"))!;
        Assert.Equal(s.TrainerId, Assert.Single(list).UserId);
    }

    [Fact]
    public async Task Only_a_trainer_of_this_club_can_be_assigned_and_only_by_an_admin()
    {
        var s = await NewClubAsync();
        var other = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var adminId = await fixture.WithDbAsync(db =>
            Task.FromResult(db.ClubUserRoles.Where(r => r.ClubId == s.ClubId && r.Role == ClubRoles.Admin).Select(r => r.UserId).First()));

        Assert.Equal(HttpStatusCode.BadRequest, (await s.Admin.PutAsync($"/api/groups/{groupId}/trainers/{adminId}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Admin.PutAsync($"/api/groups/{groupId}/trainers/{other.TrainerId}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Admin.PutAsync($"/api/groups/{groupId}/trainers/999999999", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Trainer.PutAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}", null)).StatusCode);
        Assert.Empty((await s.Admin.GetFromJsonAsync<List<TrainerInfo>>($"/api/groups/{groupId}/trainers"))!);
    }

    [Fact]
    public async Task Removing_a_trainer_takes_away_their_access_to_the_group()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        await s.Admin.PutAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}", null);
        Assert.Equal(HttpStatusCode.OK, (await s.Trainer.GetAsync($"/api/groups/{groupId}/members")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await s.Admin.DeleteAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await s.Trainer.GetAsync($"/api/groups/{groupId}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Admin.DeleteAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Trainer.DeleteAsync($"/api/groups/{groupId}/trainers/{s.TrainerId}")).StatusCode);
    }

    // ----- the groups of one member -------------------------------------------------------------

    [Fact]
    public async Task An_admin_sees_all_groups_of_a_member_open_ones_first()
    {
        var s = await NewClubAsync();
        var old = await CreateGroupAsync(s, "A old group");
        var current = await CreateGroupAsync(s, "B current group");
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");
        await JoinAsync(s.Admin, old, memberId, Today.AddDays(-60));
        await LeaveAsync(s.Admin, old, memberId, Today.AddDays(-30));
        await JoinAsync(s.Admin, current, memberId, Today.AddDays(-5));

        var groups = (await s.Admin.GetFromJsonAsync<List<MemberGroupInfo>>($"/api/members/{memberId}/groups"))!;

        Assert.Equal(2, groups.Count);
        Assert.Equal("B current group", groups[0].GroupName);
        Assert.Null(groups[0].LeftOn);
        Assert.Equal("A old group", groups[1].GroupName);
        Assert.Equal(Today.AddDays(-30), groups[1].LeftOn);
        Assert.False(string.IsNullOrEmpty(groups[0].SportName));
    }

    [Fact]
    public async Task A_trainer_sees_only_their_own_groups_of_a_member_and_only_members_they_train()
    {
        var s = await NewClubAsync();
        var mine = await CreateGroupAsync(s, "Mine");
        var theirs = await CreateGroupAsync(s, "Theirs");
        var shared = await AddMemberAsync(s.ClubId, "U obje grupe");
        var stranger = await AddMemberAsync(s.ClubId, "Samo tuđa grupa");
        await JoinAsync(s.Admin, mine, shared);
        await JoinAsync(s.Admin, theirs, shared);
        await JoinAsync(s.Admin, theirs, stranger);
        await s.Admin.PutAsync($"/api/groups/{mine}/trainers/{s.TrainerId}", null);

        var groups = (await s.Trainer.GetFromJsonAsync<List<MemberGroupInfo>>($"/api/members/{shared}/groups"))!;

        Assert.Equal("Mine", Assert.Single(groups).GroupName);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Trainer.GetAsync($"/api/members/{stranger}/groups")).StatusCode);
    }

    [Fact]
    public async Task A_member_sees_their_own_groups_but_not_those_of_other_members()
    {
        var s = await NewClubAsync();
        var groupId = await CreateGroupAsync(s);
        var memberId = await AddMemberAsync(s.ClubId, "Ana Anić");
        var otherMemberId = await AddMemberAsync(s.ClubId, "Netko drugi");
        await JoinAsync(s.Admin, groupId, memberId);

        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Member, s.ClubId);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = s.ClubId, MemberId = memberId, UserId = userId, AccessAs = ClubRoles.Member });
            await db.SaveChangesAsync();
        });
        var member = await SignInAsync(email);

        Assert.Single((await member.GetFromJsonAsync<List<MemberGroupInfo>>($"/api/members/{memberId}/groups"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/members/{otherMemberId}/groups")).StatusCode);
    }
}
