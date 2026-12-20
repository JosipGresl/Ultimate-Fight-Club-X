using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Bringing a former member back, and the club-day default of the join and leave dates. Every test has its own club.</summary>
[Collection(ApiCollection.Name)]
public class MemberRejoinTests(ApiFixture fixture)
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

    private async Task<(long ClubId, long AdminId, HttpClient Admin)> NewClubAsync(string? timezone = null)
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            if (timezone is not null) club.Settings = new ClubSettings { Timezone = timezone };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var email = NewEmail();
        var adminId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        return (clubId, adminId, await SignInAsync(email));
    }

    private async Task<HttpClient> NewUserAsync(long clubId, string role)
    {
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, role, clubId);
        return await SignInAsync(email);
    }

    private Task<long> NewMemberAsync(long clubId, DateOnly? leftOn, bool anonymized = false) => fixture.WithDbAsync(async db =>
    {
        var member = new Member
        {
            ClubId = clubId, FullName = $"Member {Guid.NewGuid():N}", DateOfBirth = new DateOnly(1995, 5, 5),
            JoinedOn = Today.AddYears(-2), LeftOn = leftOn, AnonymizedAt = anonymized ? DateTimeOffset.UtcNow : null
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member.Id;
    });

    private Task<Member> MemberAsync(long id) =>
        fixture.WithDbAsync(async db => await db.Members.AsNoTracking().SingleAsync(m => m.Id == id));

    private Task<int> RejoinAuditCountAsync(long memberId) =>
        fixture.WithDbAsync(async db => await db.AuditLog.CountAsync(a => a.Action == "member.rejoin" && a.EntityId == memberId));

    // ----- rejoin ---------------------------------------------------------------------------

    [Fact]
    public async Task An_admin_brings_a_former_member_back_and_the_join_date_stays()
    {
        var (clubId, adminId, admin) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: Today.AddMonths(-3));
        var before = await MemberAsync(memberId);

        var response = await admin.PostAsync($"/api/members/{memberId}/rejoin", null);
        var detail = await response.Content.ReadFromJsonAsync<MemberDetail>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(detail!.LeftOn);
        Assert.Equal(before.JoinedOn, detail.JoinedOn);
        Assert.Null((await MemberAsync(memberId)).LeftOn);
        var active = await admin.GetFromJsonAsync<List<MemberSummary>>("/api/members");
        Assert.True(active!.Any(m => m.Id == memberId));
    }

    [Fact]
    public async Task Bringing_a_member_back_is_written_to_the_audit_log_without_personal_data()
    {
        var (clubId, adminId, admin) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: Today.AddDays(-5));

        await admin.PostAsync($"/api/members/{memberId}/rejoin", null);

        var entry = await fixture.WithDbAsync(async db =>
            await db.AuditLog.AsNoTracking().SingleAsync(a => a.Action == "member.rejoin" && a.EntityId == memberId));
        Assert.Equal(clubId, entry.ClubId);
        Assert.Equal(adminId, entry.UserId);
        Assert.Equal("member", entry.EntityType);
        Assert.Null(entry.Details);
    }

    [Fact]
    public async Task A_member_who_has_not_left_cannot_be_brought_back_and_nothing_is_logged()
    {
        var (clubId, _, admin) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: null);

        var response = await admin.PostAsync($"/api/members/{memberId}/rejoin", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, await RejoinAuditCountAsync(memberId));
    }

    [Fact]
    public async Task Bringing_back_twice_is_refused_the_second_time()
    {
        var (clubId, _, admin) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: Today.AddDays(-5));

        var first = await admin.PostAsync($"/api/members/{memberId}/rejoin", null);
        var second = await admin.PostAsync($"/api/members/{memberId}/rejoin", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(1, await RejoinAuditCountAsync(memberId));
    }

    [Fact]
    public async Task An_anonymized_member_cannot_be_brought_back()
    {
        var (clubId, _, admin) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: Today.AddDays(-5), anonymized: true);

        var response = await admin.PostAsync($"/api/members/{memberId}/rejoin", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotNull((await MemberAsync(memberId)).LeftOn);
    }

    [Fact]
    public async Task A_trainer_and_a_member_cannot_bring_anyone_back()
    {
        var (clubId, _, _) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: Today.AddDays(-5));

        foreach (var role in new[] { ClubRoles.Trainer, ClubRoles.Member })
        {
            var client = await NewUserAsync(clubId, role);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/members/{memberId}/rejoin", null)).StatusCode);
        }

        Assert.NotNull((await MemberAsync(memberId)).LeftOn);
        Assert.Equal(0, await RejoinAuditCountAsync(memberId));
    }

    [Fact]
    public async Task Another_clubs_admin_and_a_missing_member_get_not_found()
    {
        var (clubId, _, _) = await NewClubAsync();
        var (_, _, other) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: Today.AddDays(-5));

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/members/{memberId}/rejoin", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync("/api/members/999999999/rejoin", null)).StatusCode);
        Assert.NotNull((await MemberAsync(memberId)).LeftOn);
    }

    [Fact]
    public async Task Someone_who_is_not_signed_in_cannot_bring_a_member_back()
    {
        var response = await fixture.CreateClient().PostAsync("/api/members/1/rejoin", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_groups_the_member_left_stay_closed_and_the_member_can_leave_again()
    {
        var (clubId, _, admin) = await NewClubAsync();
        var memberId = await NewMemberAsync(clubId, leftOn: Today.AddDays(-5));
        var groupMembershipId = await fixture.WithDbAsync(async db =>
        {
            var sport = new Sport { ClubId = clubId, Name = $"Sport {Guid.NewGuid():N}" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
            var group = new TrainingGroup { ClubId = clubId, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            var gm = new GroupMembership { ClubId = clubId, GroupId = group.Id, MemberId = memberId, JoinedOn = Today.AddYears(-1), LeftOn = Today.AddDays(-5) };
            db.GroupMemberships.Add(gm);
            await db.SaveChangesAsync();
            return gm.Id;
        });

        await admin.PostAsync($"/api/members/{memberId}/rejoin", null);
        var leave = await admin.PostAsJsonAsync($"/api/members/{memberId}/leave", new LeaveRequest(null));

        Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        var closed = await fixture.WithDbAsync(async db => await db.GroupMemberships.AsNoTracking().SingleAsync(g => g.Id == groupMembershipId));
        Assert.Equal(Today.AddDays(-5), closed.LeftOn);
    }

    // ----- "today" is the club's today ---------------------------------------------------------

    [Fact]
    public async Task A_new_member_gets_the_clubs_today_as_join_date_and_can_be_ended_the_same_day()
    {
        // Kiritimati is UTC+14, so for 14 hours of every day the club's date is a day ahead of the UTC date.
        var (_, _, admin) = await NewClubAsync(timezone: "Pacific/Kiritimati");
        var clubToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati")).DateTime);

        var created = await admin.PostAsJsonAsync("/api/members",
            new SaveMemberRequest($"Member {Guid.NewGuid():N}", new DateOnly(1995, 5, 5), null, null, null));
        var member = await created.Content.ReadFromJsonAsync<MemberDetail>();
        var left = await admin.PostAsJsonAsync($"/api/members/{member!.Id}/leave", new LeaveRequest(null));
        var ended = await left.Content.ReadFromJsonAsync<MemberDetail>();

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(clubToday, member.JoinedOn);
        Assert.Equal(HttpStatusCode.OK, left.StatusCode);
        Assert.Equal(clubToday, ended!.LeftOn);
    }
}
