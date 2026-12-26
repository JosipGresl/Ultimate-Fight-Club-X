using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UfcX.Api.Auth;
using UfcX.Api.Documents;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Removing the personal data of a former member.</summary>
[Collection(ApiCollection.Name)]
public class MemberAnonymizationTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = fixture.CreateClient();
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null))).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return client;
    }

    private sealed record Setup(HttpClient Admin, long MemberId, long AccountId, string Email, string StorageKey);

    /// <summary>A former member with a scan, a paid period, an account, a notice and an invitation.</summary>
    private async Task<Setup> NewSetupAsync(bool left = true)
    {
        var admin = await SignInAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword);
        var memberId = await fixture.AddMemberAsync("Ana Horvat", new DateOnly(1995, 5, 5));
        var email = NewEmail();
        var accountId = await fixture.AddUserAsync(email, Password, ClubRoles.Member);

        var form = new MultipartFormDataContent();
        var bytes = new byte[512];
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.CopyTo(bytes, 0);
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "scan.jpg");
        form.Add(new StringContent(Today.ToString("yyyy-MM-dd")), "performedOn");
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsync($"/api/members/{memberId}/medical-exams", form)).StatusCode);

        var key = await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = fixture.ClubId, MemberId = memberId, UserId = accountId, AccessAs = ClubRoles.Member });
            var plan = new FeePlan { ClubId = fixture.ClubId, Name = $"Plan {Guid.NewGuid():N}", MinSports = 99, MaxSports = 99, Amount = 50m, ValidFrom = Today.AddYears(-5).AddDays(-(int)(memberId % 100_000)), ValidUntil = Today.AddYears(-5).AddDays(-(int)(memberId % 100_000)) };
            db.FeePlans.Add(plan);
            await db.SaveChangesAsync();
            db.MembershipPeriods.Add(new MembershipPeriod { ClubId = fixture.ClubId, MemberId = memberId, PlanId = plan.Id, SportsCount = 1, ValidFrom = Today.AddMonths(-2), ValidUntil = Today.AddMonths(-1), AmountDue = 50m, Status = PeriodStatus.Paid });
            db.Notifications.Add(new Notification { ClubId = fixture.ClubId, RecipientUserId = accountId, MemberId = memberId, Type = NotificationTypes.Custom, Title = "Ana Horvat", Body = "Ana Horvat", DedupeKey = Guid.NewGuid().ToString("N"), CreatedAt = DateTimeOffset.UtcNow });
            var member = await db.Members.FirstAsync(m => m.Id == memberId);
            member.Oib = null;
            if (left) member.LeftOn = Today;
            await db.SaveChangesAsync();
            return await db.Set<Document>().Where(d => d.MemberId == memberId).Select(d => d.StorageKey).SingleAsync();
        });
        return new Setup(admin, memberId, accountId, email, key);
    }

    private async Task<bool> FileExistsAsync(string key)
    {
        using var scope = fixture.Services.CreateScope();
        await using var stream = await scope.ServiceProvider.GetRequiredService<IFileStore>().OpenReadAsync(key, CancellationToken.None);
        return stream is not null;
    }

    private static Task<HttpResponseMessage> AnonymizeAsync(HttpClient client, long id) => client.PostAsync($"/api/members/{id}/anonymize", null);

    [Fact]
    public async Task Everything_personal_goes_and_the_payments_stay()
    {
        var s = await NewSetupAsync();
        Assert.True(await FileExistsAsync(s.StorageKey));

        Assert.Equal(HttpStatusCode.NoContent, (await AnonymizeAsync(s.Admin, s.MemberId)).StatusCode);

        var member = (await s.Admin.GetFromJsonAsync<MemberDetail>($"/api/members/{s.MemberId}"))!;
        Assert.Equal(MemberAnonymization.AnonymousName, member.FullName);
        Assert.Null(member.DateOfBirth);
        Assert.Null(member.Oib);
        Assert.True(member.IsAnonymized);
        Assert.False(await FileExistsAsync(s.StorageKey));
        await fixture.WithDbAsync(async db =>
        {
            Assert.Equal(0, await db.Set<Document>().CountAsync(d => d.MemberId == s.MemberId));
            Assert.Equal(0, await db.Set<MedicalExam>().CountAsync(d => d.MemberId == s.MemberId));
            Assert.Equal(0, await db.Notifications.CountAsync(d => d.MemberId == s.MemberId));
            Assert.Equal(0, await db.MemberUserLinks.CountAsync(d => d.MemberId == s.MemberId));
            Assert.Equal(1, await db.MembershipPeriods.CountAsync(d => d.MemberId == s.MemberId));
            var account = await db.AppUsers.AsNoTracking().SingleAsync(u => u.Id == s.AccountId);
            Assert.False(account.Email == s.Email);
            Assert.False(account.DisplayName == s.Email);
            Assert.False(account.IsActive);
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(s.Email, Password, null))).StatusCode);
    }

    [Fact]
    public async Task A_current_member_is_refused_and_doing_it_twice_too()
    {
        var current = await NewSetupAsync(left: false);
        Assert.Equal(HttpStatusCode.Conflict, (await AnonymizeAsync(current.Admin, current.MemberId)).StatusCode);
        Assert.True(await FileExistsAsync(current.StorageKey));

        var former = await NewSetupAsync();
        await AnonymizeAsync(former.Admin, former.MemberId);
        Assert.Equal(HttpStatusCode.Conflict, (await AnonymizeAsync(former.Admin, former.MemberId)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await former.Admin.PutAsJsonAsync($"/api/members/{former.MemberId}",
            new SaveMemberRequest("Ana Horvat", new DateOnly(1995, 5, 5), null, null, null))).StatusCode);
    }

    [Fact]
    public async Task An_account_with_another_role_keeps_working()
    {
        var s = await NewSetupAsync();
        await fixture.WithDbAsync(async db =>
        {
            db.ClubUserRoles.Add(new ClubUserRole { ClubId = fixture.ClubId, UserId = s.AccountId, Role = ClubRoles.Trainer });
            await db.SaveChangesAsync();
        });

        await AnonymizeAsync(s.Admin, s.MemberId);

        var me = await (await SignInAsync(s.Email)).GetFromJsonAsync<MeResponse>("/api/me");
        Assert.Equal(new[] { ClubRoles.Trainer }, me!.Roles.ToArray());
        Assert.Empty(me.Members);
    }

    [Fact]
    public async Task Only_an_admin_may_do_it()
    {
        var s = await NewSetupAsync();
        var trainer = NewEmail();
        await fixture.AddUserAsync(trainer, Password, ClubRoles.Trainer);

        Assert.Equal(HttpStatusCode.Forbidden, (await AnonymizeAsync(await SignInAsync(trainer), s.MemberId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AnonymizeAsync(fixture.CreateClient(), s.MemberId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AnonymizeAsync(s.Admin, 999999999)).StatusCode);
        Assert.True(await FileExistsAsync(s.StorageKey));
    }
}
