using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Groups;
using UfcX.Core.Auth;
using UfcX.Core.Dashboard;

namespace UfcX.Api.Tests;

/// <summary>Every test works in its own new club, so the figures are exactly what the test set up.</summary>
[Collection(ApiCollection.Name)]
public class DashboardTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private sealed record TestClub(long Id, HttpClient Admin);

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    /// <summary>A new club with an admin and a 50 EUR plan for one sport.</summary>
    private async Task<TestClub> NewClubAsync()
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            db.FeePlans.Add(new FeePlan { ClubId = club.Id, Name = "One sport", MinSports = 1, MaxSports = null, Amount = 50m, ValidFrom = Today.AddYears(-1) });
            await db.SaveChangesAsync();
            return club.Id;
        });

        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        return new TestClub(clubId, await SignInAsync(email));
    }

    private Task<long> NewMemberAsync(long clubId, DateOnly? joinedOn = null) => fixture.WithDbAsync(async db =>
    {
        var member = new Member
        {
            ClubId = clubId, FullName = $"Member {Guid.NewGuid():N}", DateOfBirth = new DateOnly(1995, 5, 5),
            JoinedOn = joinedOn ?? Today.AddMonths(-2)
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member.Id;
    });

    private Task<long> NewGroupAsync(long clubId, string name) => fixture.WithDbAsync(async db =>
    {
        var sport = new Sport { ClubId = clubId, Name = $"Sport {Guid.NewGuid():N}" };
        db.Sports.Add(sport);
        await db.SaveChangesAsync();
        var group = new TrainingGroup { ClubId = clubId, SportId = sport.Id, Name = name };
        db.TrainingGroups.Add(group);
        await db.SaveChangesAsync();
        return group.Id;
    });

    private Task JoinAsync(long clubId, long memberId, long groupId) => fixture.WithDbAsync(async db =>
    {
        db.GroupMemberships.Add(new GroupMembership { ClubId = clubId, GroupId = groupId, MemberId = memberId, JoinedOn = Today.AddMonths(-1) });
        await db.SaveChangesAsync();
    });

    private static async Task<ClubDashboardData> GetAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/dashboard");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ClubDashboardData>())!;
    }

    [Fact]
    public async Task An_admin_sees_the_counts_of_the_club_and_a_member_who_left_is_not_counted()
    {
        var club = await NewClubAsync();
        var groupId = await NewGroupAsync(club.Id, "Boks");
        var a = await NewMemberAsync(club.Id);
        var b = await NewMemberAsync(club.Id);
        var newcomer = await NewMemberAsync(club.Id, joinedOn: Today);
        var left = await NewMemberAsync(club.Id);
        await JoinAsync(club.Id, a, groupId);
        await JoinAsync(club.Id, b, groupId);
        await fixture.WithDbAsync(async db =>
        {
            db.Members.Single(m => m.Id == left).LeftOn = Today.AddDays(-1);
            await db.SaveChangesAsync();
        });

        var data = await GetAsync(club.Admin);

        Assert.Equal(3, data.ActiveMembers);
        Assert.Equal(1, data.NewThisMonth);                       // only the newcomer joined this month
        Assert.Equal(3, data.FeesNoPayment);
        Assert.Equal(0, data.FeesOverdue);
        var group = data.Groups.Single();
        Assert.Equal("Boks", group.Name);
        Assert.Equal(2, group.MembersCount);
        Assert.Equal(0, group.Sessions);
        Assert.Equal(0m, data.RevenueThisMonth);
        Assert.Equal(6, data.RevenueByMonth!.Count);
        Assert.Contains(data.Inactive, i => i.MemberId == a);          // joined two months ago, never came
        Assert.DoesNotContain(data.Inactive, i => i.MemberId == newcomer);
        Assert.DoesNotContain(data.Inactive, i => i.MemberId == left);
    }

    [Fact]
    public async Task A_cash_payment_shows_up_as_revenue_and_removes_the_member_from_the_late_ones()
    {
        var club = await NewClubAsync();
        var groupId = await NewGroupAsync(club.Id, "Boks");
        var memberId = await NewMemberAsync(club.Id);
        await JoinAsync(club.Id, memberId, groupId);
        var before = await GetAsync(club.Admin);

        var issued = await club.Admin.PostAsync($"/api/members/{memberId}/membership-periods", null);
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        var period = (await issued.Content.ReadFromJsonAsync<UfcX.Api.Fees.PeriodInfo>())!;
        Assert.Equal(HttpStatusCode.OK, (await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null)).StatusCode);

        var after = await GetAsync(club.Admin);

        Assert.Equal(1, before.FeesNoPayment);
        Assert.Equal(0, after.FeesNoPayment);
        Assert.Equal(50m, after.RevenueThisMonth);
        Assert.Equal(50m, after.RevenueByMonth![^1].Amount);
    }

    [Fact]
    public async Task Recorded_attendance_gives_the_group_an_average_and_the_member_is_no_longer_inactive()
    {
        var club = await NewClubAsync();
        var groupId = await NewGroupAsync(club.Id, "Boks");
        var present = await NewMemberAsync(club.Id);
        var absent = await NewMemberAsync(club.Id);
        await JoinAsync(club.Id, present, groupId);
        await JoinAsync(club.Id, absent, groupId);

        var now = DateTimeOffset.UtcNow;
        var created = await club.Admin.PostAsJsonAsync($"/api/groups/{groupId}/sessions", new CreateSessionRequest(now.AddMinutes(-30), now.AddMinutes(60)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var session = (await created.Content.ReadFromJsonAsync<SessionSummary>())!;
        var saved = await club.Admin.PutAsJsonAsync($"/api/sessions/{session.Id}/attendance",
            new RecordAttendanceRequest([new AttendanceEntry(present, "present"), new AttendanceEntry(absent, "absent")]));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var data = await GetAsync(club.Admin);

        var group = data.Groups.Single();
        Assert.Equal(1, group.Sessions);
        Assert.Equal(1.0, group.AveragePresent);                        // one of two was there
        Assert.DoesNotContain(data.Inactive, i => i.MemberId == present);
        Assert.Contains(data.Inactive, i => i.MemberId == absent);      // marked absent is not "seen"
    }

    [Fact]
    public async Task A_trainer_sees_only_their_group_and_members_and_no_money()
    {
        var club = await NewClubAsync();
        var mine = await NewGroupAsync(club.Id, "Moja");
        var other = await NewGroupAsync(club.Id, "Tuđa");
        var inMine = await NewMemberAsync(club.Id);
        var inOther = await NewMemberAsync(club.Id);
        await JoinAsync(club.Id, inMine, mine);
        await JoinAsync(club.Id, inOther, other);

        var email = NewEmail();
        var trainerId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Trainer, club.Id);
        await fixture.WithDbAsync(async db =>
        {
            db.GroupTrainers.Add(new GroupTrainer { ClubId = club.Id, GroupId = mine, UserId = trainerId });
            await db.SaveChangesAsync();
        });
        var trainer = await SignInAsync(email);

        var data = await GetAsync(trainer);

        Assert.Equal(1, data.ActiveMembers);
        Assert.Equal("Moja", data.Groups.Single().Name);
        Assert.Null(data.RevenueThisMonth);
        Assert.Null(data.RevenueByMonth);
        Assert.Equal(inMine, data.Inactive.Single().MemberId);
    }

    [Fact]
    public async Task A_member_cannot_see_the_overview()
    {
        var club = await NewClubAsync();
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Member, club.Id);
        var member = await SignInAsync(email);

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/dashboard")).StatusCode);
    }

    [Fact]
    public async Task Nobody_without_a_token_gets_anything()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync("/api/dashboard")).StatusCode);
    }
}
