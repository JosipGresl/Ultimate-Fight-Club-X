using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Clubs;
using UfcX.Api.Domain;
using UfcX.Api.Fees;
using UfcX.Api.Groups;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Everything that changes members, money or access leaves a line in the audit log.</summary>
[Collection(ApiCollection.Name)]
public class AuditCoverageTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private async Task<(long ClubId, HttpClient Admin)> NewClubAsync()
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        var client = fixture.CreateClient();
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null))).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return (clubId, client);
    }

    private static async Task<List<string>> ActionsAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<List<AuditEntryInfo>>("/api/audit-log"))!.OrderBy(e => e.Id).Select(e => e.Action).ToList();

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.IsSuccessStatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task A_members_whole_life_in_the_club_is_in_the_log()
    {
        var (clubId, admin) = await NewClubAsync();
        var trainerId = await fixture.AddUserInClubAsync(NewEmail(), Password, ClubRoles.Trainer, clubId);
        var sport = await OkAsync<SportInfo>(admin.PostAsJsonAsync("/api/sports", new CreateSportRequest("Boxing")));
        var group = await OkAsync<GroupSummary>(admin.PostAsJsonAsync("/api/groups", new CreateGroupRequest(sport.Id, "Kids")));

        var member = await OkAsync<MemberDetail>(admin.PostAsJsonAsync("/api/members", new SaveMemberRequest("Ana", new DateOnly(1995, 5, 5), null, Today.AddDays(-5), null)));
        await OkAsync<MemberDetail>(admin.PutAsJsonAsync($"/api/members/{member.Id}", new SaveMemberRequest("Ana Horvat", new DateOnly(1995, 5, 5), null, null, null)));
        await admin.PutAsync($"/api/groups/{group.Id}/trainers/{trainerId}", null);
        await OkAsync<GroupMemberInfo>(admin.PostAsJsonAsync($"/api/groups/{group.Id}/members", new JoinGroupRequest(member.Id, null)));
        await OkAsync<FeePlanSummary>(admin.PostAsJsonAsync("/api/fee-plans", new CreateFeePlanRequest("One", 1, 1, 50m, Today.AddDays(-30), null, 1)));
        var period = await OkAsync<PeriodInfo>(admin.PostAsync($"/api/members/{member.Id}/membership-periods", null));
        await OkAsync<PeriodInfo>(admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null));
        await admin.PostAsJsonAsync($"/api/groups/{group.Id}/members/{member.Id}/leave", new LeaveGroupRequest(null));
        await admin.DeleteAsync($"/api/groups/{group.Id}/trainers/{trainerId}");
        await OkAsync<MemberDetail>(admin.PostAsJsonAsync($"/api/members/{member.Id}/leave", new LeaveRequest(null)));

        Assert.Equal(new[]
        {
            "member.create", "member.update", "group.trainer_add", "member.group_join", "fee_plan.create", "payment.cash",
            "member.group_leave", "group.trainer_remove", "member.leave"
        }, (await ActionsAsync(admin)).ToArray());
    }

    [Fact]
    public async Task Changing_prices_and_settings_is_in_the_log()
    {
        var (_, admin) = await NewClubAsync();
        var plan = await OkAsync<FeePlanSummary>(admin.PostAsJsonAsync("/api/fee-plans", new CreateFeePlanRequest("One", 1, 1, 50m, Today, null, 1)));

        await OkAsync<FeePlanSummary>(admin.PutAsJsonAsync($"/api/fee-plans/{plan.Id}", new UpdateFeePlanRequest("One", 1, 1, 55m, Today, null, 1)));
        await OkAsync<ClubSettingsInfo>(admin.PutAsJsonAsync("/api/club/settings", new ClubSettingsRequest("Europe/Zagreb", 12, [7, 1], [30, 7])));

        Assert.Equal(new[] { "fee_plan.create", "fee_plan.update", "settings.update" }, (await ActionsAsync(admin)).ToArray());
    }

    [Fact]
    public async Task A_refused_change_leaves_no_line()
    {
        var (_, admin) = await NewClubAsync();

        await admin.PostAsJsonAsync("/api/members", new SaveMemberRequest("", new DateOnly(1995, 5, 5), null, null, null));
        await admin.PostAsJsonAsync("/api/members/999999999/leave", new LeaveRequest(null));
        await admin.DeleteAsync("/api/groups/999999999/trainers/1");

        Assert.Empty(await ActionsAsync(admin));
    }

    [Fact]
    public async Task A_wrong_password_is_in_the_log_of_the_club_without_a_name_and_an_unknown_address_is_not()
    {
        var (clubId, admin) = await NewClubAsync();
        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Trainer, clubId);
        var anyone = fixture.CreateClient();

        await anyone.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "wrong-password", null));
        await anyone.PostAsJsonAsync("/api/auth/login", new LoginRequest(NewEmail(), "wrong-password", null));

        var entry = Assert.Single((await admin.GetFromJsonAsync<List<AuditEntryInfo>>("/api/audit-log"))!);
        Assert.Equal("user.login_failed", entry.Action);
        Assert.Equal(userId, entry.EntityId);
        Assert.Null(entry.UserId);
        var details = await fixture.WithDbAsync(async db => await db.AuditLog.Where(a => a.Id == entry.Id).Select(a => a.Details).SingleAsync());
        Assert.Null(details);
    }
}
