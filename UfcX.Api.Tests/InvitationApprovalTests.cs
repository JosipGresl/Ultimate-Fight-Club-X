using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>
/// A trainer may ask for an invitation, but an admin approves it and only the admin gets the code. Otherwise a trainer
/// could invite their own second address as "guardian" and open medical scans they must not see.
/// </summary>
[Collection(ApiCollection.Name)]
public class InvitationApprovalTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private sealed record Setup(long ClubId, long ChildId, HttpClient Admin, HttpClient Trainer);

    /// <summary>A club with an admin, and a trainer who trains a ten-year-old.</summary>
    private async Task<Setup> NewSetupAsync()
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var (adminEmail, trainerEmail) = (NewEmail(), NewEmail());
        await fixture.AddUserInClubAsync(adminEmail, Password, ClubRoles.Admin, clubId);
        var trainerId = await fixture.AddUserInClubAsync(trainerEmail, Password, ClubRoles.Trainer, clubId);

        var childId = await fixture.WithDbAsync(async db =>
        {
            var member = new Member { ClubId = clubId, FullName = "Child", DateOfBirth = Today.AddYears(-10), JoinedOn = Today.AddYears(-1) };
            db.Members.Add(member);
            var sport = new Sport { ClubId = clubId, Name = "Boxing" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
            var group = new TrainingGroup { ClubId = clubId, SportId = sport.Id, Name = "Kids" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = clubId, GroupId = group.Id, UserId = trainerId });
            db.GroupMemberships.Add(new GroupMembership { ClubId = clubId, GroupId = group.Id, MemberId = member.Id, JoinedOn = Today.AddMonths(-1) });
            await db.SaveChangesAsync();
            return member.Id;
        });
        return new Setup(clubId, childId, await SignInAsync(adminEmail), await SignInAsync(trainerEmail));
    }

    private static async Task<CreateInvitationResponse> InviteAsync(HttpClient client, string role, long memberId, string? email = null)
    {
        var response = await client.PostAsJsonAsync("/api/invitations", new CreateInvitationRequest(email ?? NewEmail(), role, memberId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreateInvitationResponse>())!;
    }

    private Task<HttpResponseMessage> AcceptAsync(string token) => fixture.CreateClient().PostAsJsonAsync(
        "/api/auth/accept-invitation", new AcceptInvitationRequest(token, Password, "New Person"));

    private static Task<HttpResponseMessage> ApproveAsync(HttpClient client, long id) =>
        client.PostAsync($"/api/invitations/{id}/approve", null);

    private static async Task<string> StateAsync(HttpClient client, long id) =>
        (await client.GetFromJsonAsync<List<InvitationInfo>>("/api/invitations?includeClosed=true"))!.Single(i => i.Id == id).State;

    [Fact]
    public async Task A_trainer_gets_no_code_and_the_request_waits_for_an_admin()
    {
        var s = await NewSetupAsync();

        var asked = await InviteAsync(s.Trainer, ClubRoles.Guardian, s.ChildId);

        Assert.Null(asked.Token);
        Assert.True(asked.NeedsApproval);
        Assert.Equal("awaiting_approval", await StateAsync(s.Admin, asked.Id));
        Assert.Equal("awaiting_approval", await StateAsync(s.Trainer, asked.Id));
    }

    [Fact]
    public async Task An_admins_own_invitation_needs_no_approval()
    {
        var s = await NewSetupAsync();

        var invitation = await InviteAsync(s.Admin, ClubRoles.Guardian, s.ChildId);

        Assert.False(invitation.NeedsApproval);
        Assert.Equal("pending", await StateAsync(s.Admin, invitation.Id));
        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync(invitation.Token!)).StatusCode);
    }

    [Fact]
    public async Task Approving_gives_the_admin_a_code_that_works_and_the_trainer_never_sees_it()
    {
        var s = await NewSetupAsync();
        var asked = await InviteAsync(s.Trainer, ClubRoles.Guardian, s.ChildId);

        var response = await ApproveAsync(s.Admin, asked.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var approved = (await response.Content.ReadFromJsonAsync<CreateInvitationResponse>())!;
        Assert.False(string.IsNullOrEmpty(approved.Token));
        Assert.DoesNotContain(approved.Token!, await s.Trainer.GetStringAsync("/api/invitations?includeClosed=true"));
        Assert.Equal("pending", await StateAsync(s.Trainer, asked.Id));
        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync(approved.Token!)).StatusCode);
    }

    [Fact]
    public async Task Only_an_admin_of_the_same_club_can_approve_and_only_once()
    {
        var s = await NewSetupAsync();
        var other = await NewSetupAsync();
        var asked = await InviteAsync(s.Trainer, ClubRoles.Guardian, s.ChildId);

        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(s.Trainer, asked.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ApproveAsync(fixture.CreateClient(), asked.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(other.Admin, asked.Id)).StatusCode);
        Assert.Equal("awaiting_approval", await StateAsync(s.Admin, asked.Id));

        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(s.Admin, asked.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(s.Admin, asked.Id)).StatusCode);
    }

    [Fact]
    public async Task A_request_that_waited_long_can_still_be_approved_and_then_lasts_a_week()
    {
        var s = await NewSetupAsync();
        var asked = await InviteAsync(s.Trainer, ClubRoles.Guardian, s.ChildId);
        var old = DateTimeOffset.UtcNow.AddDays(-20);
        await fixture.WithDbAsync(async db =>
        {
            await db.Invitations.Where(i => i.Id == asked.Id).ExecuteUpdateAsync(u => u
                .SetProperty(i => i.CreatedAt, old).SetProperty(i => i.ExpiresAt, old.AddDays(7)));
        });
        Assert.Contains((await s.Admin.GetFromJsonAsync<List<InvitationInfo>>("/api/invitations"))!, i => i.Id == asked.Id);

        var approved = (await (await ApproveAsync(s.Admin, asked.Id)).Content.ReadFromJsonAsync<CreateInvitationResponse>())!;

        Assert.True(approved.ExpiresAt > DateTimeOffset.UtcNow.AddDays(6));
        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync(approved.Token!)).StatusCode);
    }

    [Fact]
    public async Task A_guardian_request_is_refused_when_the_child_has_turned_18_meanwhile()
    {
        var s = await NewSetupAsync();
        var asked = await InviteAsync(s.Trainer, ClubRoles.Guardian, s.ChildId);
        await fixture.WithDbAsync(async db =>
        {
            await db.Members.Where(m => m.Id == s.ChildId)
                .ExecuteUpdateAsync(u => u.SetProperty(m => m.DateOfBirth, (DateOnly?)Today.AddYears(-18)));
        });

        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(s.Admin, asked.Id)).StatusCode);
    }

    [Fact]
    public async Task Asking_and_approving_are_written_to_the_audit_log_without_the_address()
    {
        var s = await NewSetupAsync();
        var asked = await InviteAsync(s.Trainer, ClubRoles.Guardian, s.ChildId);
        await ApproveAsync(s.Admin, asked.Id);

        var entries = await fixture.WithDbAsync(async db => await db.AuditLog.AsNoTracking()
            .Where(a => a.EntityType == "invitation" && a.EntityId == asked.Id).OrderBy(a => a.Id).ToListAsync());

        Assert.Equal(new[] { "invitation.request", "invitation.approve" }, entries.Select(e => e.Action).ToArray());
        Assert.True(entries.All(e => e.Details is null));
    }
}
