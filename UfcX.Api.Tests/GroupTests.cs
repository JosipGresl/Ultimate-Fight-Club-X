using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Groups;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class GroupTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private Task<HttpClient> AdminAsync() => SignInAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword);

    private Task<long> NewSportAsync() => fixture.WithDbAsync(async db =>
    {
        var sport = new Sport { ClubId = fixture.ClubId, Name = $"Sport {Guid.NewGuid():N}" };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();
        return sport.Id;
    });

    private async Task<long> NewGroupAsync()
    {
        var sportId = await NewSportAsync();
        return await fixture.WithDbAsync(async db =>
        {
            var group = new TrainingGroup { ClubId = fixture.ClubId, SportId = sportId, Name = $"Group {Guid.NewGuid():N}" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            return group.Id;
        });
    }

    /// <summary>A trainer assigned to the given group (or to a fresh one).</summary>
    private async Task<(HttpClient Client, long GroupId)> TrainerOfAsync(long? groupId = null)
    {
        var gid = groupId ?? await NewGroupAsync();
        var email = NewEmail();
        var userId = await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);
        await fixture.WithDbAsync(async db =>
        {
            db.GroupTrainers.Add(new GroupTrainer { ClubId = fixture.ClubId, GroupId = gid, UserId = userId });
            await db.SaveChangesAsync();
        });
        return (await SignInAsync(email), gid);
    }

    private async Task<long> MemberInGroupAsync(long groupId, DateOnly? joinedOn = null, DateOnly? leftOn = null)
    {
        var memberId = await fixture.AddMemberAsync($"Member {Guid.NewGuid():N}", new DateOnly(1995, 5, 5));
        await fixture.WithDbAsync(async db =>
        {
            db.GroupMemberships.Add(new GroupMembership
            {
                ClubId = fixture.ClubId, GroupId = groupId, MemberId = memberId,
                JoinedOn = joinedOn ?? Today.AddMonths(-1), LeftOn = leftOn
            });
            await db.SaveChangesAsync();
        });
        return memberId;
    }

    /// <summary>An account with the member role, linked to the member record.</summary>
    private async Task<HttpClient> AccountOfMemberAsync(long memberId)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserAsync(email, Password, ClubRoles.Member);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink
            {
                ClubId = fixture.ClubId, MemberId = memberId, UserId = userId, AccessAs = ClubRoles.Member
            });
            await db.SaveChangesAsync();
        });
        return await SignInAsync(email);
    }

    private static CreateSessionRequest SessionNow() =>
        new(DateTimeOffset.UtcNow.AddMinutes(-30), DateTimeOffset.UtcNow.AddMinutes(60));

    private static async Task<SessionSummary> CreateSessionAsync(HttpClient client, long groupId)
    {
        var response = await client.PostAsJsonAsync($"/api/groups/{groupId}/sessions", SessionNow());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SessionSummary>())!;
    }

    private static RecordAttendanceRequest Record(params (long MemberId, string Status)[] rows) =>
        new(rows.Select(r => new AttendanceEntry(r.MemberId, r.Status)).ToList());

    // ----- groups --------------------------------------------------------------------------

    [Fact]
    public async Task Groups_need_a_token() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync("/api/groups")).StatusCode);

    [Fact]
    public async Task An_admin_creates_a_group_and_the_same_name_is_a_conflict()
    {
        var admin = await AdminAsync();
        var sportId = await NewSportAsync();
        var request = new CreateGroupRequest(sportId, $"Group {Guid.NewGuid():N}");

        var first = await admin.PostAsJsonAsync("/api/groups", request);
        var second = await admin.PostAsJsonAsync("/api/groups", request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task A_group_needs_a_name_and_an_existing_sport()
    {
        var admin = await AdminAsync();
        var sportId = await NewSportAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/groups", new CreateGroupRequest(sportId, "  "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/groups", new CreateGroupRequest(-1, "Name"))).StatusCode);
    }

    [Fact]
    public async Task A_trainer_cannot_create_groups()
    {
        var (trainer, _) = await TrainerOfAsync();
        var response = await trainer.PostAsJsonAsync("/api/groups", new CreateGroupRequest(await NewSportAsync(), "Nope"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_trainer_sees_only_their_own_groups()
    {
        var (trainer, mine) = await TrainerOfAsync();
        var someoneElses = await NewGroupAsync();

        var groups = await trainer.GetFromJsonAsync<List<GroupSummary>>("/api/groups");

        Assert.Contains(groups!, g => g.Id == mine);
        Assert.DoesNotContain(groups!, g => g.Id == someoneElses);
    }

    [Fact]
    public async Task A_member_sees_only_the_groups_they_train_in()
    {
        var groupId = await NewGroupAsync();
        var otherGroup = await NewGroupAsync();
        var client = await AccountOfMemberAsync(await MemberInGroupAsync(groupId));

        var groups = await client.GetFromJsonAsync<List<GroupSummary>>("/api/groups");

        Assert.Equal(groupId, Assert.Single(groups!).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/groups/{otherGroup}/sessions")).StatusCode);
    }

    // ----- sessions ------------------------------------------------------------------------

    [Fact]
    public async Task A_trainer_creates_a_session_in_their_own_group()
    {
        var (trainer, groupId) = await TrainerOfAsync();

        var session = await CreateSessionAsync(trainer, groupId);
        var list = await trainer.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions");

        Assert.NotNull(session.TrainerUserId);
        Assert.Contains(list!, s => s.Id == session.Id);
    }

    [Fact]
    public async Task A_trainer_cannot_create_a_session_in_someone_elses_group()
    {
        var (trainer, _) = await TrainerOfAsync();
        var someoneElses = await NewGroupAsync();

        var response = await trainer.PostAsJsonAsync($"/api/groups/{someoneElses}/sessions", SessionNow());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_member_cannot_create_a_session()
    {
        var groupId = await NewGroupAsync();
        var client = await AccountOfMemberAsync(await MemberInGroupAsync(groupId));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/groups/{groupId}/sessions", SessionNow())).StatusCode);
    }

    [Fact]
    public async Task A_session_must_end_after_it_starts_and_not_last_over_six_hours()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var start = DateTimeOffset.UtcNow;

        var backwards = await admin.PostAsJsonAsync($"/api/groups/{groupId}/sessions", new CreateSessionRequest(start, start.AddMinutes(-5)));
        var tooLong = await admin.PostAsJsonAsync($"/api/groups/{groupId}/sessions", new CreateSessionRequest(start, start.AddHours(7)));

        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task A_session_sent_with_a_local_time_zone_offset_is_stored_and_listed()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var start = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(17), TimeSpan.Zero).ToOffset(TimeSpan.FromHours(2));   // what a phone in Croatia sends in summer
        var end = start.AddMinutes(90);

        var response = await admin.PostAsJsonAsync($"/api/groups/{groupId}/sessions", new CreateSessionRequest(start, end));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<SessionSummary>())!;

        var from = Uri.EscapeDataString(start.AddDays(-1).ToString("O"));
        var to = Uri.EscapeDataString(start.AddDays(1).ToString("O"));
        var list = await admin.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions?from={from}&to={to}");

        Assert.Equal(start, created.StartsAt);          // the same instant, whatever the offset
        Assert.Equal(end, created.EndsAt);
        Assert.Contains(list!, s => s.Id == created.Id && s.StartsAt == start);
    }

    // ----- attendance ----------------------------------------------------------------------

    [Fact]
    public async Task A_trainer_records_attendance_and_can_change_it()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var present = await MemberInGroupAsync(groupId);
        var absent = await MemberInGroupAsync(groupId);
        var session = await CreateSessionAsync(trainer, groupId);

        var first = await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance",
            Record((present, "present"), (absent, "absent")));
        var second = await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance",
            Record((absent, "excused")));
        var rows = await trainer.GetFromJsonAsync<List<AttendanceRow>>($"/api/sessions/{session.Id}/attendance");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(2, rows!.Count);
        Assert.Equal("present", rows.Single(r => r.MemberId == present).Status);
        Assert.Equal("excused", rows.Single(r => r.MemberId == absent).Status);
    }

    [Fact]
    public async Task Members_not_yet_recorded_show_up_with_no_status()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var memberId = await MemberInGroupAsync(groupId);
        var session = await CreateSessionAsync(trainer, groupId);

        var rows = await trainer.GetFromJsonAsync<List<AttendanceRow>>($"/api/sessions/{session.Id}/attendance");

        Assert.Null(Assert.Single(rows!, r => r.MemberId == memberId).Status);
    }

    [Fact]
    public async Task A_member_from_another_group_cannot_be_recorded()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var outsider = await MemberInGroupAsync(await NewGroupAsync());
        var session = await CreateSessionAsync(trainer, groupId);

        var response = await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance", Record((outsider, "present")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_member_who_left_before_the_session_cannot_be_recorded()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var gone = await MemberInGroupAsync(groupId, Today.AddMonths(-3), Today.AddDays(-5));
        var session = await CreateSessionAsync(trainer, groupId);

        var response = await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance", Record((gone, "present")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_status_or_a_duplicate_member_is_refused()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var memberId = await MemberInGroupAsync(groupId);
        var session = await CreateSessionAsync(trainer, groupId);

        var unknownStatus = await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance", Record((memberId, "late")));
        var duplicate = await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance",
            Record((memberId, "present"), (memberId, "absent")));

        Assert.Equal(HttpStatusCode.BadRequest, unknownStatus.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task Another_trainer_cannot_see_or_record_this_sessions_attendance()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var (otherTrainer, _) = await TrainerOfAsync();
        var memberId = await MemberInGroupAsync(groupId);
        var session = await CreateSessionAsync(trainer, groupId);

        Assert.Equal(HttpStatusCode.NotFound, (await otherTrainer.GetAsync($"/api/sessions/{session.Id}/attendance")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherTrainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance", Record((memberId, "present")))).StatusCode);
    }

    [Fact]
    public async Task A_member_cannot_record_or_read_a_sessions_attendance()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var memberId = await MemberInGroupAsync(groupId);
        var session = await CreateSessionAsync(trainer, groupId);
        var client = await AccountOfMemberAsync(memberId);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/sessions/{session.Id}/attendance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance", Record((memberId, "present")))).StatusCode);
    }

    // ----- a member's own history -----------------------------------------------------------

    [Fact]
    public async Task A_member_sees_their_own_attendance_but_not_someone_elses()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var own = await MemberInGroupAsync(groupId);
        var other = await MemberInGroupAsync(groupId);
        var session = await CreateSessionAsync(trainer, groupId);
        await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance", Record((own, "present"), (other, "absent")));
        var client = await AccountOfMemberAsync(own);

        var history = await client.GetFromJsonAsync<List<MemberAttendanceItem>>($"/api/members/{own}/attendance");

        Assert.Equal("present", Assert.Single(history!).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/members/{other}/attendance")).StatusCode);
    }

    // ----- clubs are separate ---------------------------------------------------------------

    [Fact]
    public async Task An_admin_of_another_club_cannot_reach_this_clubs_sessions()
    {
        var (trainer, groupId) = await TrainerOfAsync();
        var session = await CreateSessionAsync(trainer, groupId);
        var otherClubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Other {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, otherClubId);
        var otherAdmin = await SignInAsync(email);

        var groups = await otherAdmin.GetFromJsonAsync<List<GroupSummary>>("/api/groups");

        Assert.DoesNotContain(groups!, g => g.Id == groupId);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.GetAsync($"/api/sessions/{session.Id}/attendance")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.PostAsJsonAsync($"/api/groups/{groupId}/sessions", SessionNow())).StatusCode);
    }
}
