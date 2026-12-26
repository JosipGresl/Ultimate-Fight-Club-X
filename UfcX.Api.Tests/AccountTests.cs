using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Changing a password, the admin's account tools, and listing and revoking invitations. Every test has its own club.</summary>
[Collection(ApiCollection.Name)]
public class AccountTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private sealed record Person(long Id, string Email, HttpClient Client);

    private async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private Task<HttpResponseMessage> TryLoginAsync(string email, string password) =>
        fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));

    private async Task<long> NewClubAsync() => await fixture.WithDbAsync(async db =>
    {
        var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
        db.Clubs.Add(club);
        await db.SaveChangesAsync();
        return club.Id;
    });

    private async Task<Person> NewPersonAsync(long clubId, string role)
    {
        var email = NewEmail();
        var id = await fixture.AddUserInClubAsync(email, Password, role, clubId);
        return new Person(id, email, await SignInAsync(email));
    }

    private Task<long> NewMemberAsync(long clubId, string? name = null) => fixture.WithDbAsync(async db =>
    {
        var member = new Member
        {
            ClubId = clubId, FullName = name ?? $"Member {Guid.NewGuid():N}", DateOfBirth = new DateOnly(1995, 5, 5),
            JoinedOn = Today.AddYears(-1), CreatedAt = DateTimeOffset.UtcNow
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member.Id;
    });

    private Task<int> AuditCountAsync(string action, long entityId) => fixture.WithDbAsync(async db =>
        await db.AuditLog.CountAsync(a => a.Action == action && a.EntityId == entityId));

    private static async Task<List<AccountInfo>> AccountsAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<List<AccountInfo>>("/api/users"))!;

    private static async Task<List<InvitationInfo>> InvitationsAsync(HttpClient client, bool includeClosed = false) =>
        (await client.GetFromJsonAsync<List<InvitationInfo>>($"/api/invitations?includeClosed={(includeClosed ? "true" : "false")}"))!;

    private static async Task<CreateInvitationResponse> InviteTrainerAsync(HttpClient admin, string? email = null)
    {
        var response = await admin.PostAsJsonAsync("/api/invitations", new CreateInvitationRequest(email ?? NewEmail(), ClubRoles.Trainer, null));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreateInvitationResponse>())!;
    }

    // ----- changing your own password -------------------------------------------------------

    [Fact]
    public async Task A_person_can_change_their_own_password_and_only_the_new_one_works_afterwards()
    {
        var clubId = await NewClubAsync();
        var person = await NewPersonAsync(clubId, ClubRoles.Member);

        var response = await person.Client.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(Password, "a-brand-new-password"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(person.Email, "a-brand-new-password")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TryLoginAsync(person.Email, Password)).StatusCode);
        Assert.Equal(1, await AuditCountAsync("user.password_change", person.Id));
    }

    [Fact]
    public async Task A_wrong_current_password_is_refused_with_400_not_401_and_nothing_changes()
    {
        var clubId = await NewClubAsync();
        var person = await NewPersonAsync(clubId, ClubRoles.Trainer);

        var response = await person.Client.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest("not-my-password", "a-brand-new-password"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("currentPassword", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(person.Email, Password)).StatusCode);
        Assert.Equal(0, await AuditCountAsync("user.password_change", person.Id));
    }

    [Fact]
    public async Task A_new_password_that_is_too_short_missing_or_the_same_is_refused()
    {
        var clubId = await NewClubAsync();
        var person = await NewPersonAsync(clubId, ClubRoles.Admin);

        foreach (var (current, next, field) in new[]
        {
            ((string?)Password, (string?)"short", "newPassword"),
            (Password, null, "newPassword"),
            (Password, new string('x', 129), "newPassword"),
            (Password, Password, "newPassword"),
            (null, "a-brand-new-password", "currentPassword"),
            ("", "a-brand-new-password", "currentPassword"),
        })
        {
            var response = await person.Client.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(current, next));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(field, await response.Content.ReadAsStringAsync());
        }

        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(person.Email, Password)).StatusCode);
    }

    [Fact]
    public async Task Changing_a_password_needs_a_signed_in_person()
    {
        var response = await fixture.CreateClient().PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(Password, "a-brand-new-password"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_audit_entry_for_a_password_change_holds_no_password()
    {
        var clubId = await NewClubAsync();
        var person = await NewPersonAsync(clubId, ClubRoles.Member);

        await person.Client.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(Password, "a-brand-new-password"));

        var entry = await fixture.WithDbAsync(async db =>
            await db.AuditLog.AsNoTracking().SingleAsync(a => a.Action == "user.password_change" && a.EntityId == person.Id));
        Assert.Equal(clubId, entry.ClubId);
        Assert.Equal(person.Id, entry.UserId);
        Assert.Null(entry.Details);
    }

    // ----- the club's accounts --------------------------------------------------------------

    [Fact]
    public async Task An_admin_sees_the_accounts_of_their_own_club_with_what_they_may_do_with_each()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var otherAdmin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);
        var memberId = await NewMemberAsync(clubId, "Ana Horvat");
        var memberUser = await NewPersonAsync(clubId, ClubRoles.Member);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = clubId, MemberId = memberId, UserId = memberUser.Id, AccessAs = ClubRoles.Member, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        var otherClubId = await NewClubAsync();
        var stranger = await NewPersonAsync(otherClubId, ClubRoles.Trainer);

        var accounts = await AccountsAsync(admin.Client);

        Assert.False(accounts.Any(a => a.Id == stranger.Id));
        var self = accounts.Single(a => a.Id == admin.Id);
        Assert.True(self.IsSelf);
        Assert.False(self.CanManage);
        Assert.False(accounts.Single(a => a.Id == otherAdmin.Id).CanManage);
        var trainerRow = accounts.Single(a => a.Id == trainer.Id);
        Assert.True(trainerRow.CanManage);
        Assert.True(trainerRow.IsActive);
        Assert.Equal(new[] { ClubRoles.Trainer }, trainerRow.Roles.ToArray());
        var memberRow = accounts.Single(a => a.Id == memberUser.Id);
        Assert.True(memberRow.CanManage);
        Assert.Equal(new[] { "Ana Horvat" }, memberRow.Members.ToArray());
    }

    [Fact]
    public async Task An_account_that_also_belongs_to_another_club_cannot_be_managed()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var shared = await NewPersonAsync(clubId, ClubRoles.Trainer);
        var otherClubId = await NewClubAsync();
        await fixture.WithDbAsync(async db =>
        {
            db.ClubUserRoles.Add(new ClubUserRole { ClubId = otherClubId, UserId = shared.Id, Role = ClubRoles.Trainer });
            await db.SaveChangesAsync();
        });

        var row = (await AccountsAsync(admin.Client)).Single(a => a.Id == shared.Id);

        Assert.False(row.CanManage);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsync($"/api/users/{shared.Id}/reset-password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsync($"/api/users/{shared.Id}/deactivate", null)).StatusCode);
        // the account is in two clubs, so signing in has to say which one
        var login = await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(shared.Email, Password, clubId));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task A_trainer_and_a_member_cannot_use_the_account_tools()
    {
        var clubId = await NewClubAsync();
        var target = await NewPersonAsync(clubId, ClubRoles.Trainer);

        foreach (var role in new[] { ClubRoles.Trainer, ClubRoles.Member })
        {
            var person = await NewPersonAsync(clubId, role);

            Assert.Equal(HttpStatusCode.Forbidden, (await person.Client.GetAsync("/api/users")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await person.Client.PostAsync($"/api/users/{target.Id}/reset-password", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await person.Client.PostAsync($"/api/users/{target.Id}/deactivate", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await person.Client.PostAsync($"/api/users/{target.Id}/activate", null)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(target.Email, Password)).StatusCode);
    }

    [Fact]
    public async Task Someone_who_is_not_signed_in_cannot_list_accounts()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync("/api/users")).StatusCode);
    }

    // ----- resetting a password -------------------------------------------------------------

    [Fact]
    public async Task An_admin_can_reset_a_password_and_the_person_signs_in_with_the_temporary_one()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);

        var response = await admin.Client.PostAsync($"/api/users/{trainer.Id}/reset-password", null);
        var body = await response.Content.ReadFromJsonAsync<PasswordResetResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TemporaryPasswords.Length, body!.TemporaryPassword.Length);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(trainer.Email, body.TemporaryPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TryLoginAsync(trainer.Email, Password)).StatusCode);
    }

    [Fact]
    public async Task Every_reset_gives_a_different_password_and_the_audit_log_does_not_hold_it()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);

        var first = await (await admin.Client.PostAsync($"/api/users/{trainer.Id}/reset-password", null)).Content.ReadFromJsonAsync<PasswordResetResponse>();
        var second = await (await admin.Client.PostAsync($"/api/users/{trainer.Id}/reset-password", null)).Content.ReadFromJsonAsync<PasswordResetResponse>();

        Assert.False(first!.TemporaryPassword == second!.TemporaryPassword);
        var entries = await fixture.WithDbAsync(async db =>
            await db.AuditLog.AsNoTracking().Where(a => a.Action == "user.password_reset" && a.EntityId == trainer.Id).ToListAsync());
        Assert.Equal(2, entries.Count);
        Assert.True(entries.All(e => e.UserId == admin.Id && e.Details is null));
    }

    [Fact]
    public async Task Resetting_your_own_or_an_admins_password_or_a_stranger_is_refused_and_changes_nothing()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var otherAdmin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var stranger = await NewPersonAsync(await NewClubAsync(), ClubRoles.Trainer);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsync($"/api/users/{admin.Id}/reset-password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsync($"/api/users/{otherAdmin.Id}/reset-password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.PostAsync($"/api/users/{stranger.Id}/reset-password", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.PostAsync("/api/users/999999999/reset-password", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(admin.Email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(otherAdmin.Email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(stranger.Email, Password)).StatusCode);
    }

    // ----- deactivating and activating ------------------------------------------------------

    [Fact]
    public async Task A_deactivated_account_cannot_sign_in_and_its_token_stops_working_at_once()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);
        Assert.Equal(HttpStatusCode.OK, (await trainer.Client.GetAsync("/api/me")).StatusCode);

        var response = await admin.Client.PostAsync($"/api/users/{trainer.Id}/deactivate", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TryLoginAsync(trainer.Email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await trainer.Client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await trainer.Client.GetAsync("/api/members")).StatusCode);
        Assert.False((await AccountsAsync(admin.Client)).Single(a => a.Id == trainer.Id).IsActive);
    }

    [Fact]
    public async Task An_activated_account_can_sign_in_again()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);
        await admin.Client.PostAsync($"/api/users/{trainer.Id}/deactivate", null);

        var response = await admin.Client.PostAsync($"/api/users/{trainer.Id}/activate", null);
        var again = await SignInAsync(trainer.Email);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync("/api/me")).StatusCode);
        Assert.True((await AccountsAsync(admin.Client)).Single(a => a.Id == trainer.Id).IsActive);
    }

    [Fact]
    public async Task Doing_it_twice_is_fine_and_is_logged_once()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.PostAsync($"/api/users/{trainer.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.PostAsync($"/api/users/{trainer.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.PostAsync($"/api/users/{trainer.Id}/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.PostAsync($"/api/users/{trainer.Id}/activate", null)).StatusCode);

        Assert.Equal(1, await AuditCountAsync("user.deactivate", trainer.Id));
        Assert.Equal(1, await AuditCountAsync("user.activate", trainer.Id));
    }

    [Fact]
    public async Task You_cannot_deactivate_yourself_another_admin_or_a_stranger()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var otherAdmin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var stranger = await NewPersonAsync(await NewClubAsync(), ClubRoles.Trainer);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsync($"/api/users/{admin.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.Client.PostAsync($"/api/users/{otherAdmin.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.PostAsync($"/api/users/{stranger.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.PostAsync($"/api/users/{stranger.Id}/activate", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.Client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync(stranger.Email, Password)).StatusCode);
    }

    // ----- invitations: listing and revoking ------------------------------------------------

    [Fact]
    public async Task The_invitation_list_shows_pending_invitations_without_the_code()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var memberId = await NewMemberAsync(clubId, "Ana Horvat");
        var email = NewEmail();
        var trainerInvitation = await InviteTrainerAsync(admin.Client, email);
        var memberInvitation = await (await admin.Client.PostAsJsonAsync("/api/invitations",
            new CreateInvitationRequest(NewEmail(), ClubRoles.Member, memberId))).Content.ReadFromJsonAsync<CreateInvitationResponse>();

        var raw = await admin.Client.GetStringAsync("/api/invitations");
        var list = await InvitationsAsync(admin.Client);

        Assert.False(raw.Contains(trainerInvitation.Token!));
        Assert.False(raw.Contains(memberInvitation!.Token!));
        Assert.Equal(2, list.Count);
        var trainerRow = list.Single(i => i.Id == trainerInvitation.Id);
        Assert.Equal(email, trainerRow.Email);
        Assert.Equal(ClubRoles.Trainer, trainerRow.Role);
        Assert.Equal("pending", trainerRow.State);
        Assert.Null(trainerRow.MemberName);
        Assert.Equal(admin.Email, trainerRow.InvitedBy);   // the display name of a test account is its e-mail
        Assert.Equal("Ana Horvat", list.Single(i => i.Id == memberInvitation.Id).MemberName);
    }

    [Fact]
    public async Task Accepted_and_expired_invitations_are_listed_only_when_asked_for()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var accepted = await InviteTrainerAsync(admin.Client);
        var accept = await fixture.CreateClient().PostAsJsonAsync("/api/auth/accept-invitation",
            new AcceptInvitationRequest(accepted.Token!, Password, "New Person"));
        Assert.Equal(HttpStatusCode.Created, accept.StatusCode);
        var pending = await InviteTrainerAsync(admin.Client);
        var expiredId = await fixture.WithDbAsync(async db =>
        {
            var old = DateTimeOffset.UtcNow.AddDays(-10);
            var invitation = new Invitation
            {
                ClubId = clubId, Email = NewEmail(), Role = ClubRoles.Trainer, TokenHash = InvitationTokens.Hash(Guid.NewGuid().ToString("N")),
                InvitedByUserId = admin.Id, CreatedAt = old, ExpiresAt = old.AddDays(7), ApprovedAt = old, ApprovedByUserId = admin.Id
            };
            db.Invitations.Add(invitation);
            await db.SaveChangesAsync();
            return invitation.Id;
        });

        var open = await InvitationsAsync(admin.Client);
        var all = await InvitationsAsync(admin.Client, includeClosed: true);

        Assert.Equal(new[] { pending.Id }, open.Select(i => i.Id).ToArray());
        Assert.Equal("accepted", all.Single(i => i.Id == accepted.Id).State);
        Assert.Equal("expired", all.Single(i => i.Id == expiredId).State);
        Assert.Equal("pending", all.Single(i => i.Id == pending.Id).State);
    }

    [Fact]
    public async Task A_trainer_sees_only_their_own_invitations_and_an_admin_sees_all()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);
        var memberId = await NewMemberAsync(clubId);
        await fixture.WithDbAsync(async db =>
        {
            var sport = new Sport { ClubId = clubId, Name = $"Sport {Guid.NewGuid():N}" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
            var group = new TrainingGroup { ClubId = clubId, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = clubId, GroupId = group.Id, UserId = trainer.Id });
            db.GroupMemberships.Add(new GroupMembership { ClubId = clubId, GroupId = group.Id, MemberId = memberId, JoinedOn = Today.AddMonths(-1) });
            await db.SaveChangesAsync();
        });
        var byAdmin = await InviteTrainerAsync(admin.Client);
        var byTrainer = await (await trainer.Client.PostAsJsonAsync("/api/invitations",
            new CreateInvitationRequest(NewEmail(), ClubRoles.Member, memberId))).Content.ReadFromJsonAsync<CreateInvitationResponse>();

        var trainerSees = await InvitationsAsync(trainer.Client);
        var adminSees = await InvitationsAsync(admin.Client);

        Assert.Equal(new[] { byTrainer!.Id }, trainerSees.Select(i => i.Id).ToArray());
        Assert.Equal(2, adminSees.Count);
        Assert.True(adminSees.Any(i => i.Id == byAdmin.Id));
    }

    [Fact]
    public async Task A_member_cannot_list_or_revoke_invitations()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var invitation = await InviteTrainerAsync(admin.Client);
        var member = await NewPersonAsync(clubId, ClubRoles.Member);

        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync("/api/invitations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.DeleteAsync($"/api/invitations/{invitation.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().GetAsync("/api/invitations")).StatusCode);
    }

    [Fact]
    public async Task A_revoked_invitation_disappears_and_its_code_no_longer_works()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var invitation = await InviteTrainerAsync(admin.Client);

        var response = await admin.Client.DeleteAsync($"/api/invitations/{invitation.Id}");
        var accept = await fixture.CreateClient().PostAsJsonAsync("/api/auth/accept-invitation",
            new AcceptInvitationRequest(invitation.Token!, Password, "New Person"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, (await InvitationsAsync(admin.Client, includeClosed: true)).Count);
        Assert.Equal(HttpStatusCode.BadRequest, accept.StatusCode);
        var entry = await fixture.WithDbAsync(async db =>
            await db.AuditLog.AsNoTracking().SingleAsync(a => a.Action == "invitation.revoke" && a.EntityId == invitation.Id));
        Assert.Equal(admin.Id, entry.UserId);
        Assert.Null(entry.Details);
    }

    [Fact]
    public async Task An_invitation_that_was_used_cannot_be_revoked()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var invitation = await InviteTrainerAsync(admin.Client);
        await fixture.CreateClient().PostAsJsonAsync("/api/auth/accept-invitation", new AcceptInvitationRequest(invitation.Token!, Password, "New Person"));

        var response = await admin.Client.DeleteAsync($"/api/invitations/{invitation.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("accepted", (await InvitationsAsync(admin.Client, includeClosed: true)).Single(i => i.Id == invitation.Id).State);
    }

    [Fact]
    public async Task A_trainer_cannot_revoke_someone_elses_invitation_and_nobody_can_revoke_another_clubs()
    {
        var clubId = await NewClubAsync();
        var admin = await NewPersonAsync(clubId, ClubRoles.Admin);
        var trainer = await NewPersonAsync(clubId, ClubRoles.Trainer);
        var otherAdmin = await NewPersonAsync(await NewClubAsync(), ClubRoles.Admin);
        var invitation = await InviteTrainerAsync(admin.Client);

        Assert.Equal(HttpStatusCode.NotFound, (await trainer.Client.DeleteAsync($"/api/invitations/{invitation.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.Client.DeleteAsync($"/api/invitations/{invitation.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.DeleteAsync("/api/invitations/999999999")).StatusCode);

        Assert.Equal(1, (await InvitationsAsync(admin.Client)).Count);
    }
}
