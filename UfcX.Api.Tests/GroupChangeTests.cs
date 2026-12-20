using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Groups;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Renaming and switching off sports and groups, and moving or cancelling trainings.</summary>
[Collection(ApiCollection.Name)]
public class GroupChangeTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string NewName(string prefix) => $"{prefix} {Guid.NewGuid():N}";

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

    private Task<long> NewSportAsync(bool isActive = true, long? clubId = null) => fixture.WithDbAsync(async db =>
    {
        var sport = new Sport { ClubId = clubId ?? fixture.ClubId, Name = NewName("Sport"), IsActive = isActive };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();
        return sport.Id;
    });

    private Task<long> NewGroupInSportAsync(long sportId, bool isActive = true) => fixture.WithDbAsync(async db =>
    {
        var group = new TrainingGroup { ClubId = fixture.ClubId, SportId = sportId, Name = NewName("Group"), IsActive = isActive };
        db.TrainingGroups.Add(group);
        await db.SaveChangesAsync();
        return group.Id;
    });

    private async Task<long> NewGroupAsync(bool isActive = true) => await NewGroupInSportAsync(await NewSportAsync(), isActive);

    private Task<long> OtherClubAsync() => fixture.WithDbAsync(async db =>
    {
        var club = new Club { Name = NewName("Club") };
        db.Clubs.Add(club);
        await db.SaveChangesAsync();
        return club.Id;
    });

    private async Task<HttpClient> TrainerOfAsync(long groupId)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);
        await fixture.WithDbAsync(async db =>
        {
            db.GroupTrainers.Add(new GroupTrainer { ClubId = fixture.ClubId, GroupId = groupId, UserId = userId });
            await db.SaveChangesAsync();
        });
        return await SignInAsync(email);
    }

    private async Task<HttpClient> MemberUserAsync()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Member);
        return await SignInAsync(email);
    }

    private static DateTimeOffset At(int hour, int dayOffset = 0) =>
        new(DateTime.UtcNow.Date.AddDays(dayOffset).AddHours(hour), TimeSpan.Zero);

    private static async Task<SessionSummary> NewSessionAsync(HttpClient client, long groupId, int hour = 10)
    {
        var response = await client.PostAsJsonAsync($"/api/groups/{groupId}/sessions", new CreateSessionRequest(At(hour), At(hour + 1)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SessionSummary>())!;
    }

    private async Task RecordAttendanceAsync(HttpClient admin, long groupId, long sessionId)
    {
        var memberId = await fixture.AddMemberAsync(NewName("Member"), new DateOnly(1995, 5, 5));
        await fixture.WithDbAsync(async db =>
        {
            db.GroupMemberships.Add(new GroupMembership { ClubId = fixture.ClubId, GroupId = groupId, MemberId = memberId, JoinedOn = Today.AddMonths(-1) });
            await db.SaveChangesAsync();
        });
        var response = await admin.PutAsJsonAsync($"/api/sessions/{sessionId}/attendance",
            new RecordAttendanceRequest([new AttendanceEntry(memberId, "present")]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<int> AuditCountAsync(string action, long entityId) => fixture.WithDbAsync(async db =>
        await db.AuditLog.CountAsync(a => a.Action == action && a.EntityId == entityId));

    private static async Task<List<GroupSummary>> GroupsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<GroupSummary>>("/api/groups"))!;

    private static Task<HttpResponseMessage> PutSportAsync(HttpClient client, long id, string? name, bool? isActive) =>
        client.PutAsJsonAsync($"/api/sports/{id}", new UpdateSportRequest(name, isActive));

    private static Task<HttpResponseMessage> PutGroupAsync(HttpClient client, long id, string? name, bool? isActive) =>
        client.PutAsJsonAsync($"/api/groups/{id}", new UpdateGroupRequest(name, isActive));

    // ----- sports ---------------------------------------------------------------------------

    [Fact]
    public async Task An_admin_renames_a_sport_and_switches_it_off_and_on()
    {
        var admin = await AdminAsync();
        var sportId = await NewSportAsync();
        var name = NewName("Boks");

        var renamed = await PutSportAsync(admin, sportId, $"  {name}  ", true);
        var off = await PutSportAsync(admin, sportId, name, false);
        var on = await PutSportAsync(admin, sportId, name, true);

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(name, (await renamed.Content.ReadFromJsonAsync<SportInfo>())!.Name);
        Assert.False((await off.Content.ReadFromJsonAsync<SportInfo>())!.IsActive);
        Assert.True((await on.Content.ReadFromJsonAsync<SportInfo>())!.IsActive);
        var listed = (await admin.GetFromJsonAsync<List<SportInfo>>("/api/sports"))!.Single(s => s.Id == sportId);
        Assert.Equal(name, listed.Name);
        Assert.Equal(3, await AuditCountAsync("sport.update", sportId));
    }

    [Fact]
    public async Task A_sport_with_an_active_group_cannot_be_switched_off_until_the_group_is()
    {
        var admin = await AdminAsync();
        var sportId = await NewSportAsync();
        var groupId = await NewGroupInSportAsync(sportId);
        var name = (await admin.GetFromJsonAsync<List<SportInfo>>("/api/sports"))!.Single(s => s.Id == sportId).Name;

        var refused = await PutSportAsync(admin, sportId, name, false);
        await PutGroupAsync(admin, groupId, "Zatvorena grupa " + Guid.NewGuid().ToString("N"), false);
        var allowed = await PutSportAsync(admin, sportId, name, false);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task A_sport_name_that_is_taken_is_a_conflict_and_a_bad_request_is_refused()
    {
        var admin = await AdminAsync();
        var first = await NewSportAsync();
        var second = await NewSportAsync();
        var firstName = (await admin.GetFromJsonAsync<List<SportInfo>>("/api/sports"))!.Single(s => s.Id == first).Name;

        Assert.Equal(HttpStatusCode.Conflict, (await PutSportAsync(admin, second, firstName, true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutSportAsync(admin, second, "  ", true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutSportAsync(admin, second, new string('x', 101), true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutSportAsync(admin, second, NewName("Sport"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutSportAsync(admin, 999999999, NewName("Sport"), true)).StatusCode);
    }

    [Fact]
    public async Task Only_an_admin_changes_a_sport_and_never_one_of_another_club()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var trainer = await TrainerOfAsync(groupId);
        var member = await MemberUserAsync();
        var sportId = await NewSportAsync();
        var foreignSport = await NewSportAsync(clubId: await OtherClubAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await PutSportAsync(trainer, sportId, NewName("Sport"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutSportAsync(member, sportId, NewName("Sport"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutSportAsync(admin, foreignSport, NewName("Sport"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PutSportAsync(fixture.CreateClient(), sportId, NewName("Sport"), true)).StatusCode);
    }

    // ----- groups ---------------------------------------------------------------------------

    [Fact]
    public async Task An_admin_renames_a_group_and_the_sport_stays()
    {
        var admin = await AdminAsync();
        var sportId = await NewSportAsync();
        var groupId = await NewGroupInSportAsync(sportId);
        var name = NewName("Napredni");

        var response = await PutGroupAsync(admin, groupId, $" {name} ", true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var group = (await response.Content.ReadFromJsonAsync<GroupSummary>())!;
        Assert.Equal(name, group.Name);
        Assert.Equal(sportId, group.SportId);
        Assert.True(group.IsActive);
        Assert.Equal(name, (await GroupsAsync(admin)).Single(g => g.Id == groupId).Name);
        Assert.Equal(1, await AuditCountAsync("group.update", groupId));
    }

    [Fact]
    public async Task A_group_that_is_switched_off_takes_no_new_trainings_or_members_and_keeps_what_it_has()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var oldSession = await NewSessionAsync(admin, groupId);
        var memberId = await fixture.AddMemberAsync(NewName("Member"), new DateOnly(1995, 5, 5));
        var name = (await GroupsAsync(admin)).Single(g => g.Id == groupId).Name;

        var response = await PutGroupAsync(admin, groupId, name, false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await GroupsAsync(admin)).Single(g => g.Id == groupId).IsActive);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync($"/api/groups/{groupId}/sessions", new CreateSessionRequest(At(12), At(13)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync($"/api/groups/{groupId}/members", new JoinGroupRequest(memberId, null))).StatusCode);
        var sessions = (await admin.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions"))!;
        Assert.Equal(oldSession.Id, sessions.Single().Id);
    }

    [Fact]
    public async Task A_group_of_a_switched_off_sport_cannot_be_switched_on_and_no_group_is_made_for_such_a_sport()
    {
        var admin = await AdminAsync();
        var sportId = await NewSportAsync(isActive: false);
        var groupId = await NewGroupInSportAsync(sportId, isActive: false);
        var name = (await GroupsAsync(admin)).Single(g => g.Id == groupId).Name;

        Assert.Equal(HttpStatusCode.Conflict, (await PutGroupAsync(admin, groupId, name, true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/groups", new CreateGroupRequest(sportId, NewName("Nova")))).StatusCode);

        var sportName = (await admin.GetFromJsonAsync<List<SportInfo>>("/api/sports"))!.Single(s => s.Id == sportId).Name;
        await PutSportAsync(admin, sportId, sportName, true);
        Assert.Equal(HttpStatusCode.OK, (await PutGroupAsync(admin, groupId, name, true)).StatusCode);
    }

    [Fact]
    public async Task A_group_name_that_is_taken_is_a_conflict_and_a_bad_request_is_refused()
    {
        var admin = await AdminAsync();
        var first = await NewGroupAsync();
        var second = await NewGroupAsync();
        var firstName = (await GroupsAsync(admin)).Single(g => g.Id == first).Name;

        Assert.Equal(HttpStatusCode.Conflict, (await PutGroupAsync(admin, second, firstName, true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutGroupAsync(admin, second, "", true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutGroupAsync(admin, second, new string('x', 101), true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutGroupAsync(admin, second, NewName("Grupa"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutGroupAsync(admin, 999999999, NewName("Grupa"), true)).StatusCode);
    }

    [Fact]
    public async Task Only_an_admin_changes_a_group()
    {
        var groupId = await NewGroupAsync();
        var trainer = await TrainerOfAsync(groupId);
        var member = await MemberUserAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await PutGroupAsync(trainer, groupId, NewName("Grupa"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutGroupAsync(member, groupId, NewName("Grupa"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PutGroupAsync(fixture.CreateClient(), groupId, NewName("Grupa"), true)).StatusCode);
    }

    // ----- moving a training ----------------------------------------------------------------

    [Fact]
    public async Task An_admin_and_the_trainer_of_the_group_can_move_a_training()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var trainer = await TrainerOfAsync(groupId);
        var session = await NewSessionAsync(admin, groupId);

        var byAdmin = await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(12), At(13)));
        var byTrainer = await trainer.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(14), At(15, 0).AddMinutes(30)));

        Assert.Equal(HttpStatusCode.OK, byAdmin.StatusCode);
        Assert.Equal(At(12), (await byAdmin.Content.ReadFromJsonAsync<SessionSummary>())!.StartsAt);
        Assert.Equal(HttpStatusCode.OK, byTrainer.StatusCode);
        var moved = (await trainer.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions"))!.Single();
        Assert.Equal(At(14), moved.StartsAt);
        Assert.Equal(At(15).AddMinutes(30), moved.EndsAt);
        Assert.Equal(2, await AuditCountAsync("session.update", session.Id));
    }

    [Fact]
    public async Task A_trainer_of_another_group_and_a_member_cannot_touch_the_training()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var session = await NewSessionAsync(admin, groupId);
        var otherTrainer = await TrainerOfAsync(await NewGroupAsync());
        var member = await MemberUserAsync();

        Assert.Equal(HttpStatusCode.NotFound,
            (await otherTrainer.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(12), At(13)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherTrainer.DeleteAsync($"/api/sessions/{session.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await member.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(12), At(13)))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync($"/api/sessions/{session.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PutAsJsonAsync("/api/sessions/999999999", new UpdateSessionRequest(At(12), At(13)))).StatusCode);

        var unchanged = (await admin.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions"))!.Single();
        Assert.Equal(At(10), unchanged.StartsAt);
    }

    [Fact]
    public async Task Times_that_make_no_sense_are_refused()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var session = await NewSessionAsync(admin, groupId);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(12), At(11)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(8), At(15)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(null, At(15)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(12), null))).StatusCode);
    }

    [Fact]
    public async Task With_attendance_recorded_the_training_may_move_within_the_day_but_not_to_another_day()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var session = await NewSessionAsync(admin, groupId, hour: 10);
        await RecordAttendanceAsync(admin, groupId, session.Id);

        var sameDay = await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(11), At(12)));
        var otherDay = await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(11, 2), At(12, 2)));

        Assert.Equal(HttpStatusCode.OK, sameDay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, otherDay.StatusCode);
        var current = (await admin.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions"))!.Single();
        Assert.Equal(At(11), current.StartsAt);
    }

    [Fact]
    public async Task Without_attendance_the_training_may_move_to_another_day()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var session = await NewSessionAsync(admin, groupId);

        var response = await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(10, 1), At(11, 1)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_training_of_a_group_that_is_switched_off_cannot_be_moved_but_can_be_cancelled()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var session = await NewSessionAsync(admin, groupId);
        var name = (await GroupsAsync(admin)).Single(g => g.Id == groupId).Name;
        await PutGroupAsync(admin, groupId, name, false);

        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PutAsJsonAsync($"/api/sessions/{session.Id}", new UpdateSessionRequest(At(12), At(13)))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/sessions/{session.Id}")).StatusCode);
    }

    // ----- cancelling a training ------------------------------------------------------------

    [Fact]
    public async Task A_training_nobody_was_marked_at_can_be_cancelled()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var trainer = await TrainerOfAsync(groupId);
        var first = await NewSessionAsync(admin, groupId, hour: 10);
        var second = await NewSessionAsync(admin, groupId, hour: 14);

        var byAdmin = await admin.DeleteAsync($"/api/sessions/{first.Id}");
        var byTrainer = await trainer.DeleteAsync($"/api/sessions/{second.Id}");

        Assert.Equal(HttpStatusCode.NoContent, byAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, byTrainer.StatusCode);
        Assert.Equal(0, (await admin.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions"))!.Count);
        Assert.Equal(1, await AuditCountAsync("session.cancel", first.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/sessions/{first.Id}")).StatusCode);
    }

    [Fact]
    public async Task A_training_with_recorded_attendance_cannot_be_cancelled()
    {
        var admin = await AdminAsync();
        var groupId = await NewGroupAsync();
        var session = await NewSessionAsync(admin, groupId);
        await RecordAttendanceAsync(admin, groupId, session.Id);

        var response = await admin.DeleteAsync($"/api/sessions/{session.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(1, (await admin.GetFromJsonAsync<List<SessionSummary>>($"/api/groups/{groupId}/sessions"))!.Count);
        Assert.Equal(0, await AuditCountAsync("session.cancel", session.Id));
    }
}
