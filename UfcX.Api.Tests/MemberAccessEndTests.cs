using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Documents;
using UfcX.Api.Domain;
using UfcX.Api.Me;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Access to a member ends: at the child's 18th birthday, when the member leaves, and when an admin takes it away.</summary>
[Collection(ApiCollection.Name)]
public class MemberAccessEndTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private Task<HttpResponseMessage> LoginAsync(string email) =>
        fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = fixture.CreateClient();
        var response = await LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await response.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
        return client;
    }

    private sealed record Setup(long ClubId, long MemberId, long GroupId, long DocumentId, HttpClient Admin,
        HttpClient Trainer, long GuardianId, string GuardianEmail, HttpClient Guardian);

    /// <summary>A member of the given age with a medical scan, a trainer who trains them and a linked guardian.</summary>
    private async Task<Setup> NewSetupAsync(DateOnly dateOfBirth)
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var (admin, trainer, guardian) = (NewEmail(), NewEmail(), NewEmail());
        await fixture.AddUserInClubAsync(admin, Password, ClubRoles.Admin, clubId);
        var trainerId = await fixture.AddUserInClubAsync(trainer, Password, ClubRoles.Trainer, clubId);
        var guardianId = await fixture.AddUserInClubAsync(guardian, Password, ClubRoles.Guardian, clubId);

        var (memberId, groupId) = await fixture.WithDbAsync(async db =>
        {
            var member = new Member { ClubId = clubId, FullName = "Luka", DateOfBirth = dateOfBirth, JoinedOn = Today.AddYears(-1) };
            db.Members.Add(member);
            var sport = new Sport { ClubId = clubId, Name = "Boxing" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
            var group = new TrainingGroup { ClubId = clubId, SportId = sport.Id, Name = "Kids" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = clubId, GroupId = group.Id, UserId = trainerId });
            db.GroupMemberships.Add(new GroupMembership { ClubId = clubId, GroupId = group.Id, MemberId = member.Id, JoinedOn = Today.AddMonths(-1) });
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = clubId, MemberId = member.Id, UserId = guardianId, AccessAs = ClubRoles.Guardian });
            await db.SaveChangesAsync();
            return (member.Id, group.Id);
        });

        var adminClient = await SignInAsync(admin);
        var form = new MultipartFormDataContent();
        var bytes = new byte[512];
        new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }.CopyTo(bytes, 0);
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "scan.jpg");
        form.Add(new StringContent(Today.ToString("yyyy-MM-dd")), "performedOn");
        var upload = await adminClient.PostAsync($"/api/members/{memberId}/medical-exams", form);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var documentId = (await upload.Content.ReadFromJsonAsync<MedicalExamInfo>())!.DocumentId;

        return new Setup(clubId, memberId, groupId, documentId, adminClient, await SignInAsync(trainer),
            guardianId, guardian, await SignInAsync(guardian));
    }

    private static async Task<HttpStatusCode> OpenScanAsync(HttpClient client, long documentId) =>
        (await client.GetAsync($"/api/documents/{documentId}/file")).StatusCode;

    private static async Task<HttpStatusCode> OpenMemberAsync(HttpClient client, long memberId) =>
        (await client.GetAsync($"/api/members/{memberId}")).StatusCode;

    [Fact]
    public async Task A_guardian_opens_the_scan_until_the_day_before_the_18th_birthday()
    {
        var s = await NewSetupAsync(Today.AddYears(-18).AddDays(1));

        Assert.Equal(HttpStatusCode.OK, await OpenScanAsync(s.Guardian, s.DocumentId));
        Assert.Equal(HttpStatusCode.OK, await OpenMemberAsync(s.Guardian, s.MemberId));
    }

    [Fact]
    public async Task From_the_18th_birthday_the_guardian_sees_nothing_of_the_member()
    {
        var s = await NewSetupAsync(Today.AddYears(-18));

        Assert.Equal(HttpStatusCode.NotFound, await OpenScanAsync(s.Guardian, s.DocumentId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenMemberAsync(s.Guardian, s.MemberId));
        Assert.Equal(HttpStatusCode.NotFound, (await s.Guardian.GetAsync($"/api/members/{s.MemberId}/documents")).StatusCode);
        Assert.Empty((await s.Guardian.GetFromJsonAsync<OverviewResponse>("/api/me/overview"))!.Members);
        Assert.Empty((await s.Guardian.GetFromJsonAsync<MeResponse>("/api/me"))!.Members);
        Assert.Equal("[]", await s.Guardian.GetStringAsync("/api/groups"));
        Assert.Equal(HttpStatusCode.OK, await OpenScanAsync(s.Admin, s.DocumentId));
    }

    [Fact]
    public async Task When_the_member_leaves_the_groups_close_and_the_trainer_and_the_guardian_lose_sight_of_them()
    {
        var s = await NewSetupAsync(Today.AddYears(-10));
        Assert.Equal(HttpStatusCode.OK, await OpenMemberAsync(s.Trainer, s.MemberId));

        var leave = await s.Admin.PostAsJsonAsync($"/api/members/{s.MemberId}/leave", new LeaveRequest(null));

        Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        var group = await fixture.WithDbAsync(async db => await db.GroupMemberships.AsNoTracking().SingleAsync(g => g.MemberId == s.MemberId));
        Assert.NotNull(group.LeftOn);
        Assert.Equal(HttpStatusCode.NotFound, await OpenMemberAsync(s.Trainer, s.MemberId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenMemberAsync(s.Guardian, s.MemberId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenScanAsync(s.Guardian, s.DocumentId));
        Assert.Equal(HttpStatusCode.OK, await OpenMemberAsync(s.Admin, s.MemberId));
    }

    [Fact]
    public async Task Leaving_on_a_day_before_the_group_was_joined_closes_the_group_on_its_first_day()
    {
        var s = await NewSetupAsync(Today.AddYears(-10));

        await s.Admin.PostAsJsonAsync($"/api/members/{s.MemberId}/leave", new LeaveRequest(Today.AddMonths(-6)));

        var group = await fixture.WithDbAsync(async db => await db.GroupMemberships.AsNoTracking().SingleAsync(g => g.MemberId == s.MemberId));
        Assert.Equal(group.JoinedOn, group.LeftOn);
    }

    [Fact]
    public async Task An_admin_sees_who_has_access_and_takes_it_away_at_once()
    {
        var s = await NewSetupAsync(Today.AddYears(-10));

        var before = (await s.Admin.GetFromJsonAsync<List<MemberAccountInfo>>($"/api/members/{s.MemberId}/accounts"))!;
        var removed = await s.Admin.DeleteAsync($"/api/members/{s.MemberId}/accounts/{s.GuardianId}");

        var row = Assert.Single(before);
        Assert.Equal(s.GuardianEmail, row.Email);
        Assert.Equal(ClubRoles.Guardian, row.AccessAs);
        Assert.True(row.HasAccess);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await OpenScanAsync(s.Guardian, s.DocumentId));   // the old token, straight away
        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(s.GuardianEmail)).StatusCode); // no role is left
        Assert.Equal(HttpStatusCode.NotFound, (await s.Admin.DeleteAsync($"/api/members/{s.MemberId}/accounts/{s.GuardianId}")).StatusCode);
    }

    [Fact]
    public async Task A_guardian_of_two_keeps_the_other_child()
    {
        var s = await NewSetupAsync(Today.AddYears(-10));
        var sisterId = await fixture.WithDbAsync(async db =>
        {
            var sister = new Member { ClubId = s.ClubId, FullName = "Ana", DateOfBirth = Today.AddYears(-8), JoinedOn = Today.AddYears(-1) };
            db.Members.Add(sister);
            await db.SaveChangesAsync();
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = s.ClubId, MemberId = sister.Id, UserId = s.GuardianId, AccessAs = ClubRoles.Guardian });
            await db.SaveChangesAsync();
            return sister.Id;
        });

        await s.Admin.DeleteAsync($"/api/members/{s.MemberId}/accounts/{s.GuardianId}");

        Assert.Equal(HttpStatusCode.NotFound, await OpenMemberAsync(s.Guardian, s.MemberId));
        Assert.Equal(HttpStatusCode.OK, await OpenMemberAsync(s.Guardian, sisterId));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(s.GuardianEmail)).StatusCode);
    }

    [Fact]
    public async Task Only_an_admin_of_the_club_looks_at_or_removes_access()
    {
        var s = await NewSetupAsync(Today.AddYears(-10));
        var other = await NewSetupAsync(Today.AddYears(-10));
        var url = $"/api/members/{s.MemberId}/accounts";

        Assert.Equal(HttpStatusCode.Forbidden, (await s.Trainer.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Guardian.DeleteAsync($"{url}/{s.GuardianId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.DeleteAsync($"{url}/{s.GuardianId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await OpenScanAsync(s.Guardian, s.DocumentId));
    }
}
