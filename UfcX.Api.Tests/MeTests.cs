using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Me;
using UfcX.Api.Reminders;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Every test works in its own new club.</summary>
[Collection(ApiCollection.Name)]
public class MeTests(ApiFixture fixture)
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

    private sealed record Setup(long ClubId, long PlanId, long AdminId, HttpClient Admin);

    private async Task<Setup> NewClubAsync()
    {
        var (clubId, planId) = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            var plan = new FeePlan { ClubId = club.Id, Name = "One sport", MinSports = 1, MaxSports = 1, Amount = 50m, ValidFrom = Today.AddYears(-1) };
            db.FeePlans.Add(plan);
            await db.SaveChangesAsync();
            return (club.Id, plan.Id);
        });
        var email = NewEmail();
        var adminId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        return new Setup(clubId, planId, adminId, await SignInAsync(email));
    }

    private Task<long> AddMemberAsync(Setup s, string name, string? groupName = null, DateOnly? dateOfBirth = null) =>
        fixture.WithDbAsync(async db =>
        {
            var member = new Member { ClubId = s.ClubId, FullName = name, DateOfBirth = dateOfBirth ?? new DateOnly(1995, 5, 5), JoinedOn = Today.AddMonths(-6) };
            db.Members.Add(member);
            await db.SaveChangesAsync();

            if (groupName is not null)
            {
                var sport = new Sport { ClubId = s.ClubId, Name = $"Sport {Guid.NewGuid():N}" };
                db.Sports.Add(sport);
                await db.SaveChangesAsync();
                var group = new TrainingGroup { ClubId = s.ClubId, SportId = sport.Id, Name = groupName };
                db.TrainingGroups.Add(group);
                await db.SaveChangesAsync();
                db.GroupMemberships.Add(new GroupMembership { ClubId = s.ClubId, GroupId = group.Id, MemberId = member.Id, JoinedOn = Today.AddMonths(-3) });
                await db.SaveChangesAsync();
            }
            return member.Id;
        });

    private async Task<(long UserId, HttpClient Client)> AddAccountAsync(Setup s, string role, params long[] memberIds)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, role, s.ClubId);
        await fixture.WithDbAsync(async db =>
        {
            foreach (var id in memberIds)
                db.MemberUserLinks.Add(new MemberUserLink { ClubId = s.ClubId, MemberId = id, UserId = userId, AccessAs = role });
            await db.SaveChangesAsync();
        });
        return (userId, await SignInAsync(email));
    }

    private Task PaidUntilAsync(Setup s, long memberId, int validUntilInDays) => fixture.WithDbAsync(async db =>
    {
        db.MembershipPeriods.Add(new MembershipPeriod
        {
            ClubId = s.ClubId, MemberId = memberId, PlanId = s.PlanId, SportsCount = 1,
            ValidFrom = Today.AddDays(validUntilInDays).AddMonths(-1).AddDays(1), ValidUntil = Today.AddDays(validUntilInDays),
            AmountDue = 50m, Status = PeriodStatus.Paid
        });
        await db.SaveChangesAsync();
    });

    private Task ExamUntilAsync(Setup s, long memberId, int validUntilInDays) => fixture.WithDbAsync(async db =>
    {
        db.Set<MedicalExam>().Add(new MedicalExam
        {
            ClubId = s.ClubId, MemberId = memberId, RecordedByUserId = s.AdminId,
            PerformedOn = Today.AddDays(validUntilInDays).AddYears(-1), ValidUntil = Today.AddDays(validUntilInDays)
        });
        await db.SaveChangesAsync();
    });

    private static async Task<OverviewResponse> MeAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/me/overview");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OverviewResponse>())!;
    }

    [Fact]
    public async Task The_endpoint_needs_a_sign_in()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync("/api/me/overview")).StatusCode);
    }

    [Fact]
    public async Task A_member_who_is_in_order_has_nothing_highlighted_except_the_missing_consent()
    {
        var s = await NewClubAsync();
        var memberId = await AddMemberAsync(s, "Ana Horvat", "Početnici");
        await PaidUntilAsync(s, memberId, 20);
        await ExamUntilAsync(s, memberId, 200);
        var (_, client) = await AddAccountAsync(s, ClubRoles.Member, memberId);

        var me = await MeAsync(client);

        var m = Assert.Single(me.Members);
        Assert.Equal("Ana Horvat", m.FullName);
        Assert.Equal("Active", m.Membership.Standing);
        Assert.Equal(Today.AddDays(20), m.Membership.PaidUntil);
        Assert.Equal("Active", m.Medical.Standing);
        Assert.Equal("Početnici", Assert.Single(m.Groups));
        Assert.False(m.Consent.Present);
        Assert.Equal("Consent", Assert.Single(m.Attention));
    }

    [Fact]
    public async Task An_expiring_membership_and_an_expired_exam_are_highlighted()
    {
        var s = await NewClubAsync();
        var memberId = await AddMemberAsync(s, "Ana Horvat", "Početnici");
        await PaidUntilAsync(s, memberId, 3);
        await ExamUntilAsync(s, memberId, -10);
        var (_, client) = await AddAccountAsync(s, ClubRoles.Member, memberId);

        var m = Assert.Single((await MeAsync(client)).Members);

        Assert.Equal("ExpiringSoon", m.Membership.Standing);
        Assert.Equal("Expired", m.Medical.Standing);
        Assert.Equal(["Membership", "MedicalExam", "Consent"], m.Attention);
    }

    [Fact]
    public async Task A_member_with_no_payment_and_no_exam_shows_none()
    {
        var s = await NewClubAsync();
        var memberId = await AddMemberAsync(s, "Ana Horvat");
        var (_, client) = await AddAccountAsync(s, ClubRoles.Member, memberId);

        var m = Assert.Single((await MeAsync(client)).Members);

        Assert.Equal("None", m.Membership.Standing);
        Assert.Null(m.Membership.PaidUntil);
        Assert.Equal("None", m.Medical.Standing);
    }

    [Fact]
    public async Task A_member_sees_the_amount_they_owe_for_an_unpaid_period()
    {
        var s = await NewClubAsync();
        var memberId = await AddMemberAsync(s, "Ana Horvat", "Početnici");
        await fixture.WithDbAsync(async db =>
        {
            db.MembershipPeriods.Add(new MembershipPeriod
            {
                ClubId = s.ClubId, MemberId = memberId, PlanId = s.PlanId, SportsCount = 1,
                ValidFrom = Today, ValidUntil = Today.AddMonths(1).AddDays(-1), AmountDue = 50m, Status = PeriodStatus.Pending
            });
            await db.SaveChangesAsync();
        });
        var (_, client) = await AddAccountAsync(s, ClubRoles.Member, memberId);

        var m = Assert.Single((await MeAsync(client)).Members);

        Assert.Equal(50m, m.Membership.AmountDue);
        Assert.Equal("EUR", m.Membership.Currency);
    }

    [Fact]
    public async Task A_guardian_sees_each_of_their_children_and_nobody_else()
    {
        var s = await NewClubAsync();
        var first = await AddMemberAsync(s, "Luka Horvat", dateOfBirth: Today.AddYears(-10));
        var second = await AddMemberAsync(s, "Maja Horvat", dateOfBirth: Today.AddYears(-12));
        await AddMemberAsync(s, "Tuđe dijete", dateOfBirth: Today.AddYears(-11));
        var (_, client) = await AddAccountAsync(s, ClubRoles.Guardian, first, second);

        var me = await MeAsync(client);

        Assert.Equal(["Luka Horvat", "Maja Horvat"], me.Members.Select(m => m.FullName).ToArray());
        // children need a guardian's consent
        Assert.Equal("guardian", me.Members[0].Consent.RequiredKind);
    }

    [Fact]
    public async Task An_admin_sees_only_their_own_members_not_the_whole_club()
    {
        var s = await NewClubAsync();
        await AddMemberAsync(s, "Ana Horvat");

        Assert.Empty((await MeAsync(s.Admin)).Members);
    }

    [Fact]
    public async Task A_member_who_left_the_club_is_not_shown()
    {
        var s = await NewClubAsync();
        var memberId = await AddMemberAsync(s, "Ana Horvat");
        var (_, client) = await AddAccountAsync(s, ClubRoles.Member, memberId);
        await fixture.WithDbAsync(async db =>
        {
            (await db.Members.FindAsync(memberId))!.LeftOn = Today.AddDays(-1);
            await db.SaveChangesAsync();
        });

        Assert.Empty((await MeAsync(client)).Members);
    }

    [Fact]
    public async Task The_number_of_unread_notices_goes_down_when_one_is_read()
    {
        var s = await NewClubAsync();
        var memberId = await AddMemberAsync(s, "Ana Horvat", "Početnici");
        await PaidUntilAsync(s, memberId, 5);
        var (_, client) = await AddAccountAsync(s, ClubRoles.Member, memberId);
        await s.Admin.PostAsync("/api/reminders/run", null);

        Assert.Equal(1, (await MeAsync(client)).UnreadNotifications);

        var notices = await client.GetFromJsonAsync<List<NotificationInfo>>("/api/notifications");
        await client.PostAsync($"/api/notifications/{notices![0].Id}/read", null);

        Assert.Equal(0, (await MeAsync(client)).UnreadNotifications);
    }

    [Fact]
    public async Task The_reminder_days_of_the_club_decide_when_a_membership_counts_as_expiring()
    {
        var s = await NewClubAsync();
        var memberId = await AddMemberAsync(s, "Ana Horvat");
        await PaidUntilAsync(s, memberId, 12);
        var (_, client) = await AddAccountAsync(s, ClubRoles.Member, memberId);

        Assert.Equal("Active", Assert.Single((await MeAsync(client)).Members).Membership.Standing);   // default warning is 7 days

        await fixture.WithDbAsync(async db =>
        {
            var settings = db.ClubSettings.FirstOrDefault(c => c.ClubId == s.ClubId);
            if (settings is null)
            {
                settings = new ClubSettings { ClubId = s.ClubId };
                db.ClubSettings.Add(settings);
            }
            settings.MembershipReminderDays = [14, 3];
            await db.SaveChangesAsync();
        });

        Assert.Equal("ExpiringSoon", Assert.Single((await MeAsync(client)).Members).Membership.Standing);
    }
}
