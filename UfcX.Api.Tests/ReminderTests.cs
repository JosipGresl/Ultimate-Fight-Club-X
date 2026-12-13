using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Reminders;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>
/// The reminders look at a whole club, so every test uses its own new club
/// and cannot disturb the others.
/// </summary>
[Collection(ApiCollection.Name)]
public class ReminderTests(ApiFixture fixture)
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

    private sealed record Setup(long ClubId, long MemberId, long PlanId, long GroupId, long AdminId, HttpClient Admin);

    /// <summary>A new club with an admin, a plan, a group and one member who trains in that group.</summary>
    private async Task<Setup> NewClubAsync(string memberName = "Ana Horvat")
    {
        var (clubId, planId, groupId, memberId) = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();

            var plan = new FeePlan { ClubId = club.Id, Name = "One sport", MinSports = 1, MaxSports = 1, Amount = 50m, ValidFrom = Today.AddYears(-1) };
            var sport = new Sport { ClubId = club.Id, Name = $"Sport {Guid.NewGuid():N}" };
            db.FeePlans.Add(plan);
            db.Sports.Add(sport);
            await db.SaveChangesAsync();

            var group = new TrainingGroup { ClubId = club.Id, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
            var member = new Member { ClubId = club.Id, FullName = memberName, DateOfBirth = new DateOnly(1995, 5, 5), JoinedOn = Today.AddMonths(-6) };
            db.TrainingGroups.Add(group);
            db.Members.Add(member);
            await db.SaveChangesAsync();

            db.GroupMemberships.Add(new GroupMembership { ClubId = club.Id, GroupId = group.Id, MemberId = member.Id, JoinedOn = Today.AddMonths(-3) });
            await db.SaveChangesAsync();
            return (club.Id, plan.Id, group.Id, member.Id);
        });

        var email = NewEmail();
        var adminId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        return new Setup(clubId, memberId, planId, groupId, adminId, await SignInAsync(email));
    }

    private async Task<(long UserId, HttpClient Client)> AddMemberAccountAsync(Setup s)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Member, s.ClubId);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = s.ClubId, MemberId = s.MemberId, UserId = userId, AccessAs = ClubRoles.Member });
            await db.SaveChangesAsync();
        });
        return (userId, await SignInAsync(email));
    }

    private async Task<(long UserId, HttpClient Client)> AddTrainerAsync(Setup s, bool inGroup = true)
    {
        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Trainer, s.ClubId);
        if (inGroup)
            await fixture.WithDbAsync(async db =>
            {
                db.GroupTrainers.Add(new GroupTrainer { ClubId = s.ClubId, GroupId = s.GroupId, UserId = userId });
                await db.SaveChangesAsync();
            });
        return (userId, await SignInAsync(email));
    }

    private Task<long> AddPaidPeriodAsync(Setup s, int validUntilInDays) => fixture.WithDbAsync(async db =>
    {
        var period = new MembershipPeriod
        {
            ClubId = s.ClubId, MemberId = s.MemberId, PlanId = s.PlanId, SportsCount = 1,
            ValidFrom = Today.AddDays(validUntilInDays).AddMonths(-1).AddDays(1), ValidUntil = Today.AddDays(validUntilInDays),
            AmountDue = 50m, Status = PeriodStatus.Paid
        };
        db.MembershipPeriods.Add(period);
        await db.SaveChangesAsync();
        return period.Id;
    });

    private Task<long> AddExamAsync(Setup s, int validUntilInDays) => fixture.WithDbAsync(async db =>
    {
        var exam = new MedicalExam
        {
            ClubId = s.ClubId, MemberId = s.MemberId, RecordedByUserId = s.AdminId,
            PerformedOn = Today.AddDays(validUntilInDays).AddYears(-1), ValidUntil = Today.AddDays(validUntilInDays)
        };
        db.Set<MedicalExam>().Add(exam);
        await db.SaveChangesAsync();
        return exam.Id;
    });

    private static async Task<ReminderRunResult> RunAsync(HttpClient admin)
    {
        var response = await admin.PostAsync("/api/reminders/run", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ReminderRunResult>())!;
    }

    private static async Task<List<NotificationInfo>> NotificationsAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/notifications");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<NotificationInfo>>())!;
    }

    // ---------- who is told

    [Fact]
    public async Task A_membership_that_runs_out_soon_notifies_the_member_and_the_trainer_of_the_group()
    {
        var s = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(s);
        var (_, trainer) = await AddTrainerAsync(s);
        await AddPaidPeriodAsync(s, validUntilInDays: 5);   // inside the 7-day window

        var result = await RunAsync(s.Admin);

        Assert.Equal(2, result.Created);
        var memberNotice = Assert.Single(await NotificationsAsync(member));
        var trainerNotice = Assert.Single(await NotificationsAsync(trainer));
        Assert.Equal("membership_expiring", memberNotice.Type);
        Assert.Equal("membership_expiring", trainerNotice.Type);
        Assert.Contains("Ana Horvat", memberNotice.Body);
        Assert.Equal(Today.AddDays(5), memberNotice.RelatedDate);
        Assert.Equal(s.MemberId, memberNotice.MemberId);
    }

    [Fact]
    public async Task A_trainer_of_another_group_is_not_told()
    {
        var s = await NewClubAsync();
        var (_, stranger) = await AddTrainerAsync(s, inGroup: false);
        await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 5);

        await RunAsync(s.Admin);

        Assert.Empty(await NotificationsAsync(stranger));
    }

    [Fact]
    public async Task A_trainer_whose_member_already_left_the_group_is_not_told()
    {
        var s = await NewClubAsync();
        var (_, trainer) = await AddTrainerAsync(s);
        await fixture.WithDbAsync(async db =>
        {
            var gm = await db.GroupMemberships.SingleAsync(g => g.MemberId == s.MemberId);
            gm.LeftOn = Today.AddDays(-10);
            await db.SaveChangesAsync();
        });
        await AddPaidPeriodAsync(s, 5);

        await RunAsync(s.Admin);

        Assert.Empty(await NotificationsAsync(trainer));
    }

    [Fact]
    public async Task A_deactivated_account_is_not_told()
    {
        var s = await NewClubAsync();
        var (userId, member) = await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 5);
        await fixture.WithDbAsync(async db =>
        {
            (await db.AppUsers.SingleAsync(u => u.Id == userId)).IsActive = false;
            await db.SaveChangesAsync();
        });

        var result = await RunAsync(s.Admin);

        Assert.Equal(0, result.Created);
    }

    // ---------- what is not sent

    [Fact]
    public async Task A_membership_that_runs_out_far_in_the_future_sends_nothing()
    {
        var s = await NewClubAsync();
        await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 20);

        Assert.Equal(0, (await RunAsync(s.Admin)).Created);
    }

    [Fact]
    public async Task An_unpaid_period_does_not_count()
    {
        var s = await NewClubAsync();
        await AddMemberAccountAsync(s);
        await fixture.WithDbAsync(async db =>
        {
            db.MembershipPeriods.Add(new MembershipPeriod
            {
                ClubId = s.ClubId, MemberId = s.MemberId, PlanId = s.PlanId, SportsCount = 1,
                ValidFrom = Today.AddDays(-25), ValidUntil = Today.AddDays(5), AmountDue = 50m, Status = PeriodStatus.Pending
            });
            await db.SaveChangesAsync();
        });

        Assert.Equal(0, (await RunAsync(s.Admin)).Created);
    }

    [Fact]
    public async Task A_renewal_replaces_the_old_period_so_the_member_is_not_warned()
    {
        var s = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 3);                   // the old one, about to end
        await fixture.WithDbAsync(async db =>              // the next month is already paid
        {
            db.MembershipPeriods.Add(new MembershipPeriod
            {
                ClubId = s.ClubId, MemberId = s.MemberId, PlanId = s.PlanId, SportsCount = 1,
                ValidFrom = Today.AddDays(4), ValidUntil = Today.AddDays(4).AddMonths(1).AddDays(-1),
                AmountDue = 50m, Status = PeriodStatus.Paid
            });
            await db.SaveChangesAsync();
        });

        await RunAsync(s.Admin);

        Assert.Empty(await NotificationsAsync(member));
    }

    [Fact]
    public async Task A_member_who_left_the_club_is_not_reminded()
    {
        var s = await NewClubAsync();
        await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 5);
        await fixture.WithDbAsync(async db =>
        {
            (await db.Members.SingleAsync(m => m.Id == s.MemberId)).LeftOn = Today.AddDays(-1);
            await db.SaveChangesAsync();
        });

        Assert.Equal(0, (await RunAsync(s.Admin)).Created);
    }

    // ---------- repeating

    [Fact]
    public async Task Running_twice_creates_each_notice_only_once()
    {
        var s = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 5);

        var first = await RunAsync(s.Admin);
        var second = await RunAsync(s.Admin);

        Assert.Equal(1, first.Created);
        Assert.Equal(0, second.Created);
        Assert.Equal(1, second.AlreadyExisting);
        Assert.Single(await NotificationsAsync(member));
    }

    [Fact]
    public async Task Each_notice_gets_a_push_and_an_email_delivery()
    {
        var s = await NewClubAsync();
        var (userId, _) = await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 5);

        await RunAsync(s.Admin);

        var deliveries = await fixture.WithDbAsync(db => db.Notifications
            .Where(n => n.RecipientUserId == userId)
            .SelectMany(n => n.Deliveries.Select(d => d.Channel + ":" + d.Status))
            .OrderBy(x => x).ToListAsync());
        Assert.Equal(["email:pending", "push:pending"], deliveries);
    }

    [Fact]
    public async Task A_later_reminder_day_creates_a_new_notice_for_the_same_period()
    {
        var s = await NewClubAsync();
        var (userId, member) = await AddMemberAccountAsync(s);
        var periodId = await AddPaidPeriodAsync(s, 5);
        await RunAsync(s.Admin);

        // time moves on: the same period now ends in 1 day
        await fixture.WithDbAsync(async db =>
        {
            (await db.MembershipPeriods.SingleAsync(p => p.Id == periodId)).ValidUntil = Today.AddDays(1);
            await db.SaveChangesAsync();
        });
        var second = await RunAsync(s.Admin);

        Assert.Equal(1, second.Created);
        var notices = await NotificationsAsync(member);
        Assert.Equal(2, notices.Count);
    }

    // ---------- expired + medical exam

    [Fact]
    public async Task A_membership_that_just_expired_gets_an_expired_notice()
    {
        var s = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, -3);

        await RunAsync(s.Admin);

        Assert.Equal("membership_expired", Assert.Single(await NotificationsAsync(member)).Type);
    }

    [Fact]
    public async Task A_membership_that_expired_long_ago_gets_nothing()
    {
        var s = await NewClubAsync();
        await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, -40);

        Assert.Equal(0, (await RunAsync(s.Admin)).Created);
    }

    [Fact]
    public async Task A_medical_exam_that_runs_out_notifies_the_member_with_a_text_that_says_no_more_than_that()
    {
        var s = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(s);
        await AddExamAsync(s, validUntilInDays: 20);   // inside the 30-day window

        await RunAsync(s.Admin);

        var notice = Assert.Single(await NotificationsAsync(member));
        Assert.Equal("medical_expiring", notice.Type);
        Assert.StartsWith("Liječnički pregled za člana Ana Horvat vrijedi do", notice.Body);
    }

    [Fact]
    public async Task The_settings_of_the_club_decide_the_reminder_days()
    {
        var s = await NewClubAsync();
        await AddMemberAccountAsync(s);
        await AddPaidPeriodAsync(s, 10);   // outside the default 7 days
        Assert.Equal(0, (await RunAsync(s.Admin)).Created);

        await fixture.WithDbAsync(async db =>
        {
            var settings = await db.ClubSettings.SingleOrDefaultAsync(c => c.ClubId == s.ClubId);
            if (settings is null)
            {
                settings = new ClubSettings { ClubId = s.ClubId };
                db.ClubSettings.Add(settings);
            }
            settings.MembershipReminderDays = [14, 3];
            await db.SaveChangesAsync();
        });

        Assert.Equal(1, (await RunAsync(s.Admin)).Created);
    }

    // ---------- the endpoints

    [Fact]
    public async Task Only_an_admin_can_start_the_reminders()
    {
        var s = await NewClubAsync();
        var (_, trainer) = await AddTrainerAsync(s);
        var (_, member) = await AddMemberAccountAsync(s);

        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.PostAsync("/api/reminders/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync("/api/reminders/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().PostAsync("/api/reminders/run", null)).StatusCode);
    }

    [Fact]
    public async Task A_person_sees_only_their_own_notifications_and_can_mark_them_read()
    {
        var s = await NewClubAsync();
        var (_, member) = await AddMemberAccountAsync(s);
        var (_, trainer) = await AddTrainerAsync(s);
        await AddPaidPeriodAsync(s, 5);
        await RunAsync(s.Admin);

        var mine = Assert.Single(await NotificationsAsync(member));
        Assert.Null(mine.ReadAt);

        // someone else's notice looks like no notice
        var theirs = Assert.Single(await NotificationsAsync(trainer));
        Assert.Equal(HttpStatusCode.NotFound, (await member.PostAsync($"/api/notifications/{theirs.Id}/read", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await member.PostAsync($"/api/notifications/{mine.Id}/read", null)).StatusCode);
        Assert.NotNull(Assert.Single(await NotificationsAsync(member)).ReadAt);
        Assert.Empty(await (await member.GetAsync("/api/notifications?unreadOnly=true")).Content.ReadFromJsonAsync<List<NotificationInfo>>() ?? []);
    }

    [Fact]
    public async Task Another_club_does_not_get_this_clubs_notifications()
    {
        var a = await NewClubAsync();
        var b = await NewClubAsync("Marko Kovač");
        var (_, memberB) = await AddMemberAccountAsync(b);
        await AddMemberAccountAsync(a);
        await AddPaidPeriodAsync(a, 5);

        await RunAsync(a.Admin);

        Assert.Empty(await NotificationsAsync(memberB));
    }
}
