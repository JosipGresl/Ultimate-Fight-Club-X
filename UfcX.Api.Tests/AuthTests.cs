using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class AuthTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<(HttpClient Client, LoginResponse Login)> SignInAsync(string email, string password = Password)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return (client, login);
    }

    /// <summary>The trainer trains a group the member is in now.</summary>
    private async Task PutMemberInTrainersGroupAsync(long trainerUserId, long memberId) =>
        await fixture.WithDbAsync(async db =>
        {
            var sport = new Sport { ClubId = fixture.ClubId, Name = $"Sport {Guid.NewGuid():N}" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
            var group = new TrainingGroup { ClubId = fixture.ClubId, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = fixture.ClubId, GroupId = group.Id, UserId = trainerUserId });
            db.GroupMemberships.Add(new GroupMembership
            {
                ClubId = fixture.ClubId, GroupId = group.Id, MemberId = memberId,
                JoinedOn = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-1)
            });
            await db.SaveChangesAsync();
        });

    private Task<(HttpClient Client, LoginResponse Login)> SignInAsAdminAsync() =>
        SignInAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword);

    private static Task<HttpResponseMessage> InviteAsync(HttpClient client, string email, string role, long? memberId = null) =>
        client.PostAsJsonAsync("/api/invitations", new CreateInvitationRequest(email, role, memberId));

    private static async Task<CreateInvitationResponse> InviteSucceedsAsync(HttpClient client, string email, string role, long? memberId = null)
    {
        var response = await InviteAsync(client, email, role, memberId);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreateInvitationResponse>())!;
    }

    private Task<HttpResponseMessage> AcceptAsync(string token, string password = Password, string displayName = "New Person") =>
        fixture.CreateClient().PostAsJsonAsync("/api/auth/accept-invitation", new AcceptInvitationRequest(token, password, displayName));

    // ----- signing in -----------------------------------------------------------------------

    [Fact]
    public async Task Signing_in_with_the_right_password_returns_a_token_with_the_roles()
    {
        var (_, login) = await SignInAsAdminAsync();

        Assert.False(string.IsNullOrEmpty(login.AccessToken));
        Assert.Equal(fixture.ClubId, login.User.ClubId);
        Assert.Equal(new[] { ClubRoles.Admin }, login.User.Roles.ToArray());
    }

    [Fact]
    public async Task Signing_in_with_a_wrong_password_is_unauthorized()
    {
        var response = await fixture.CreateClient().PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(ApiFixture.AdminEmail, "not-the-password", null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_e_mail_gets_the_same_answer_as_a_wrong_password()
    {
        var client = fixture.CreateClient();

        var wrongPassword = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(ApiFixture.AdminEmail, "not-the-password", null));
        var unknownEmail = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(NewEmail(), "not-the-password", null));

        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        Assert.Equal(
            (await ReadJsonAsync(wrongPassword)).GetProperty("title").GetString(),
            (await ReadJsonAsync(unknownEmail)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task The_case_of_the_e_mail_does_not_matter()
    {
        var (_, login) = await SignInAsync(ApiFixture.AdminEmail.ToUpperInvariant(), ApiFixture.AdminPassword);

        Assert.Equal(ApiFixture.AdminEmail, login.User.Email);
    }

    [Fact]
    public async Task A_deactivated_account_cannot_sign_in()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Trainer, isActive: false);

        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_account_without_a_club_cannot_sign_in()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, role: null);

        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ----- the signed-in account ------------------------------------------------------------

    [Fact]
    public async Task A_request_without_a_token_is_unauthorized()
    {
        var response = await fixture.CreateClient().GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_token_identifies_the_account()
    {
        var (client, _) = await SignInAsAdminAsync();

        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");

        Assert.Equal(ApiFixture.AdminEmail, me!.Email);
        Assert.Equal(fixture.ClubId, me.ClubId);
        Assert.Equal(new[] { ClubRoles.Admin }, me.Roles.ToArray());
    }

    [Fact]
    public async Task A_tampered_token_is_rejected()
    {
        var (client, login) = await SignInAsAdminAsync();

        var parts = login.AccessToken.Split('.');
        var payload = parts[1].ToCharArray();
        payload[10] = payload[10] == 'a' ? 'b' : 'a';
        var tampered = $"{parts[0]}.{new string(payload)}.{parts[2]}";

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tampered);
        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ----- who may invite whom --------------------------------------------------------------

    [Fact]
    public async Task An_admin_can_invite_a_trainer_and_only_the_hash_of_the_token_is_stored()
    {
        var (client, _) = await SignInAsAdminAsync();

        var invitation = await InviteSucceedsAsync(client, NewEmail(), ClubRoles.Trainer);

        var stored = await fixture.WithDbAsync(db => db.Invitations.FirstOrDefaultAsync(i => i.Id == invitation.Id));
        Assert.NotNull(stored);
        Assert.Equal(InvitationTokens.Hash(invitation.Token!), stored!.TokenHash);
        Assert.NotEqual(invitation.Token!, stored.TokenHash);
    }

    [Fact]
    public async Task A_trainer_can_invite_members_but_not_other_staff()
    {
        var (adminClient, _) = await SignInAsAdminAsync();
        var trainerEmail = NewEmail();
        var trainerInvitation = await InviteSucceedsAsync(adminClient, trainerEmail, ClubRoles.Trainer);
        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync(trainerInvitation.Token!)).StatusCode);
        var (trainerClient, trainerLogin) = await SignInAsync(trainerEmail);
        var memberId = await fixture.AddMemberAsync("Member For Trainer", new DateOnly(1995, 5, 5));
        await PutMemberInTrainersGroupAsync(trainerLogin.User.Id, memberId);

        Assert.Equal(HttpStatusCode.Forbidden, (await InviteAsync(trainerClient, NewEmail(), ClubRoles.Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await InviteAsync(trainerClient, NewEmail(), ClubRoles.Trainer)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await InviteAsync(trainerClient, NewEmail(), ClubRoles.Member, memberId)).StatusCode);
    }

    [Fact]
    public async Task A_trainer_cannot_invite_a_member_outside_their_groups()
    {
        var (adminClient, _) = await SignInAsAdminAsync();
        var trainerEmail = NewEmail();
        var trainerInvitation = await InviteSucceedsAsync(adminClient, trainerEmail, ClubRoles.Trainer);
        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync(trainerInvitation.Token!)).StatusCode);
        var (trainerClient, _) = await SignInAsync(trainerEmail);
        var outsider = await fixture.AddMemberAsync("Not In Any Group", new DateOnly(1995, 5, 5));

        // The same answer as for a member that does not exist, and no invitation is made.
        Assert.Equal(HttpStatusCode.NotFound, (await InviteAsync(trainerClient, NewEmail(), ClubRoles.Member, outsider)).StatusCode);
        // The admin sees every member of the club.
        Assert.Equal(HttpStatusCode.Created, (await InviteAsync(adminClient, NewEmail(), ClubRoles.Member, outsider)).StatusCode);
    }

    [Fact]
    public async Task A_member_cannot_invite_anyone()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Member);
        var (client, _) = await SignInAsync(email);

        var response = await InviteAsync(client, NewEmail(), ClubRoles.Member, 1);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_guardian_can_only_be_invited_for_a_minor()
    {
        var (client, _) = await SignInAsAdminAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var adultId = await fixture.AddMemberAsync("Adult Member", today.AddYears(-30));
        var minorId = await fixture.AddMemberAsync("Minor Member", today.AddYears(-10));

        var forAdult = await InviteAsync(client, NewEmail(), ClubRoles.Guardian, adultId);
        var forMinor = await InviteAsync(client, NewEmail(), ClubRoles.Guardian, minorId);

        Assert.Equal(HttpStatusCode.BadRequest, forAdult.StatusCode);
        Assert.Equal(HttpStatusCode.Created, forMinor.StatusCode);
    }

    // ----- accepting an invitation ----------------------------------------------------------

    [Fact]
    public async Task Accepting_an_invitation_creates_the_account_and_the_token_works_only_once()
    {
        var (client, _) = await SignInAsAdminAsync();
        var email = NewEmail();
        var invitation = await InviteSucceedsAsync(client, email, ClubRoles.Trainer);

        var first = await AcceptAsync(invitation.Token!);
        var second = await AcceptAsync(invitation.Token!);
        var (_, login) = await SignInAsync(email);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal(new[] { ClubRoles.Trainer }, login.User.Roles.ToArray());
    }

    [Fact]
    public async Task A_member_who_accepts_is_linked_to_their_member_record()
    {
        var (adminClient, _) = await SignInAsAdminAsync();
        var memberId = await fixture.AddMemberAsync("Linked Member", new DateOnly(1995, 5, 5));
        var email = NewEmail();
        var invitation = await InviteSucceedsAsync(adminClient, email, ClubRoles.Member, memberId);

        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync(invitation.Token!)).StatusCode);
        var (client, _) = await SignInAsync(email);
        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");

        var linked = Assert.Single(me!.Members);
        Assert.Equal(memberId, linked.MemberId);
        Assert.Equal("Linked Member", linked.FullName);
        Assert.Equal(ClubRoles.Member, linked.AccessAs);
    }

    [Fact]
    public async Task An_expired_invitation_is_refused()
    {
        var (token, hash) = InvitationTokens.Generate();
        await fixture.WithDbAsync(async db =>
        {
            db.Invitations.Add(new Invitation
            {
                ClubId = fixture.ClubId,
                Email = NewEmail(),
                Role = ClubRoles.Trainer,
                TokenHash = hash,
                InvitedByUserId = fixture.AdminUserId,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-9),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-2),
                ApprovedAt = DateTimeOffset.UtcNow.AddDays(-9),   // approved, so only the expiry can be the reason
                ApprovedByUserId = fixture.AdminUserId
            });
            await db.SaveChangesAsync();
        });

        var response = await AcceptAsync(token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_token_that_does_not_exist_is_refused_with_the_same_answer()
    {
        var response = await AcceptAsync(InvitationTokens.Generate().Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_weak_password_is_refused_when_accepting()
    {
        var (client, _) = await SignInAsAdminAsync();
        var invitation = await InviteSucceedsAsync(client, NewEmail(), ClubRoles.Trainer);

        var response = await AcceptAsync(invitation.Token!, password: "short");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadJsonAsync(response)).GetProperty("errors").TryGetProperty("password", out _));
    }

    [Fact]
    public async Task An_e_mail_that_already_has_an_account_needs_the_password_of_that_account()
    {
        var (client, _) = await SignInAsAdminAsync();
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Member);
        var invitation = await InviteSucceedsAsync(client, email, ClubRoles.Trainer);

        var stranger = await AcceptAsync(invitation.Token!, password: "a-password-of-a-stranger");
        Assert.Equal(HttpStatusCode.BadRequest, stranger.StatusCode);
        Assert.True((await ReadJsonAsync(stranger)).GetProperty("errors").TryGetProperty("password", out _));
        Assert.Equal(new[] { ClubRoles.Member }, (await SignInAsync(email)).Login.User.Roles.ToArray());

        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync(invitation.Token!)).StatusCode);
        Assert.Equal(new[] { ClubRoles.Member, ClubRoles.Trainer }, (await SignInAsync(email)).Login.User.Roles.Order().ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await AcceptAsync(invitation.Token!)).StatusCode);   // used up
    }

    [Fact]
    public async Task A_parent_adds_a_second_child_to_the_same_account()
    {
        var (client, _) = await SignInAsAdminAsync();
        var born = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-9);
        var first = await fixture.AddMemberAsync("First Child", born);
        var second = await fixture.AddMemberAsync("Second Child", born);
        var email = NewEmail();
        Assert.Equal(HttpStatusCode.Created, (await AcceptAsync((await InviteSucceedsAsync(client, email, ClubRoles.Guardian, first)).Token!)).StatusCode);
        var again = await InviteSucceedsAsync(client, email.ToUpperInvariant(), ClubRoles.Guardian, second);

        var response = await AcceptAsync(again.Token!, displayName: "");   // the name of the account stays as it was

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var (parent, _) = await SignInAsync(email);
        var me = await parent.GetFromJsonAsync<MeResponse>("/api/me");
        Assert.Equal("New Person", me!.DisplayName);
        Assert.Equal(new[] { first, second }, me.Members.Select(m => m.MemberId).Order().ToArray());
    }

    [Fact]
    public async Task A_deactivated_account_cannot_come_back_with_an_invitation()
    {
        var (client, _) = await SignInAsAdminAsync();
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Member, isActive: false);
        var invitation = await InviteSucceedsAsync(client, email, ClubRoles.Trainer);

        Assert.Equal(HttpStatusCode.BadRequest, (await AcceptAsync(invitation.Token!)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(email, Password, null))).StatusCode);
    }

    [Fact]
    public async Task An_account_of_another_club_is_not_joined_to_this_one()
    {
        var (client, _) = await SignInAsAdminAsync();
        var otherClub = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Member, otherClub);
        var invitation = await InviteSucceedsAsync(client, email, ClubRoles.Trainer);

        Assert.Equal(HttpStatusCode.Conflict, (await AcceptAsync(invitation.Token!)).StatusCode);
        await SignInAsync(email);
    }
}
