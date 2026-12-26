using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class MemberTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";
    /// <summary>A random, valid OIB (ISO 7064, MOD 11,10 check digit), unique enough for a test run.</summary>
    private static string NewOib()
    {
        var digits = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString();
        var a = 10;
        foreach (var c in digits)
        {
            a = (a + (c - '0')) % 10;
            if (a == 0) a = 10;
            a = (a * 2) % 11;
        }
        var control = 11 - a;
        if (control == 10) control = 0;
        return digits + control;
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static string NewName() => $"Member {Guid.NewGuid():N}";

    private async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private Task<HttpClient> AdminAsync() => SignInAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword);

    private async Task<HttpClient> UserWithRoleAsync(string role)
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, role);
        return await SignInAsync(email);
    }

    private static SaveMemberRequest ValidRequest(string? oib = null) =>
        new(NewName(), new DateOnly(1995, 5, 5), oib, null, null);

    /// <summary>A trainer who trains one group; returns the client and the user id.</summary>
    private async Task<(HttpClient Client, long UserId, long GroupId)> TrainerWithGroupAsync()
    {
        var email = NewEmail();
        var userId = await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);
        var groupId = await fixture.WithDbAsync(async db =>
        {
            var sport = new Sport { ClubId = fixture.ClubId, Name = $"Sport {Guid.NewGuid():N}" };
            db.Sports.Add(sport);
            await db.SaveChangesAsync();
            var group = new TrainingGroup { ClubId = fixture.ClubId, SportId = sport.Id, Name = $"Group {Guid.NewGuid():N}" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = fixture.ClubId, GroupId = group.Id, UserId = userId });
            await db.SaveChangesAsync();
            return group.Id;
        });
        return (await SignInAsync(email), userId, groupId);
    }

    private Task PutInGroupAsync(long memberId, long groupId) => fixture.WithDbAsync(async db =>
    {
        db.GroupMemberships.Add(new GroupMembership
        {
            ClubId = fixture.ClubId, GroupId = groupId, MemberId = memberId,
            JoinedOn = DateOnly.FromDateTime(DateTime.UtcNow)
        });
        await db.SaveChangesAsync();
    });

    private async Task<MemberDetail> CreateAsAdminAsync(string? oib = null)
    {
        var admin = await AdminAsync();
        var response = await admin.PostAsJsonAsync("/api/members", ValidRequest(oib));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MemberDetail>())!;
    }

    // ----- sign-in is required --------------------------------------------------------------

    [Fact]
    public async Task Members_need_a_token()
    {
        var response = await fixture.CreateClient().GetAsync("/api/members");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ----- admin ----------------------------------------------------------------------------

    [Fact]
    public async Task An_admin_creates_a_member_and_sees_the_oib()
    {
        var oib = NewOib();
        var created = await CreateAsAdminAsync(oib);
        var admin = await AdminAsync();

        var detail = await admin.GetFromJsonAsync<MemberDetail>($"/api/members/{created.Id}");

        Assert.Equal(created.FullName, detail!.FullName);
        Assert.Equal(oib, detail.Oib);
    }

    [Fact]
    public async Task The_same_oib_cannot_be_used_twice_in_a_club()
    {
        var oib = NewOib();
        await CreateAsAdminAsync(oib);
        var admin = await AdminAsync();

        var second = await admin.PostAsJsonAsync("/api/members", ValidRequest(oib));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task An_invalid_oib_is_refused()
    {
        var admin = await AdminAsync();
        var response = await admin.PostAsJsonAsync("/api/members", ValidRequest("12345678901"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("errors").TryGetProperty("oib", out _));
    }

    [Fact]
    public async Task A_birth_date_in_the_future_is_refused()
    {
        var admin = await AdminAsync();
        var request = ValidRequest() with { DateOfBirth = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1) };

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/members", request)).StatusCode);
    }

    [Fact]
    public async Task An_admin_can_update_a_member()
    {
        var created = await CreateAsAdminAsync();
        var admin = await AdminAsync();
        var changed = ValidRequest() with { MembershipCategory = "Competitor" };

        var response = await admin.PutAsJsonAsync($"/api/members/{created.Id}", changed);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await admin.GetFromJsonAsync<MemberDetail>($"/api/members/{created.Id}");
        Assert.Equal(changed.FullName, detail!.FullName);
        Assert.Equal("Competitor", detail.MembershipCategory);
    }

    [Fact]
    public async Task Leaving_hides_the_member_from_the_default_list_but_not_from_includeLeft()
    {
        var created = await CreateAsAdminAsync();
        var admin = await AdminAsync();

        var leave = await admin.PostAsJsonAsync($"/api/members/{created.Id}/leave", new LeaveRequest(null));
        var again = await admin.PostAsJsonAsync($"/api/members/{created.Id}/leave", new LeaveRequest(null));
        var active = await admin.GetFromJsonAsync<List<MemberSummary>>("/api/members");
        var all = await admin.GetFromJsonAsync<List<MemberSummary>>("/api/members?includeLeft=true");

        Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.DoesNotContain(active!, m => m.Id == created.Id);
        Assert.Contains(all!, m => m.Id == created.Id && m.LeftOn is not null);
    }

    [Fact]
    public async Task Leaving_before_joining_is_refused()
    {
        var created = await CreateAsAdminAsync();
        var admin = await AdminAsync();

        var response = await admin.PostAsJsonAsync(
            $"/api/members/{created.Id}/leave", new LeaveRequest(created.JoinedOn.AddDays(-1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ----- trainer --------------------------------------------------------------------------

    [Fact]
    public async Task A_trainer_sees_only_the_members_of_their_own_groups()
    {
        var (trainer, _, groupId) = await TrainerWithGroupAsync();
        var mine = await CreateAsAdminAsync();
        var someoneElses = await CreateAsAdminAsync();
        await PutInGroupAsync(mine.Id, groupId);

        var list = await trainer.GetFromJsonAsync<List<MemberSummary>>("/api/members");

        Assert.Contains(list!, m => m.Id == mine.Id);
        Assert.DoesNotContain(list!, m => m.Id == someoneElses.Id);
    }

    [Fact]
    public async Task A_member_outside_the_trainers_groups_looks_like_it_does_not_exist()
    {
        var (trainer, _, _) = await TrainerWithGroupAsync();
        var someoneElses = await CreateAsAdminAsync();

        var response = await trainer.GetAsync($"/api/members/{someoneElses.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_trainer_never_gets_the_oib_and_cannot_change_members()
    {
        var (trainer, _, groupId) = await TrainerWithGroupAsync();
        var created = await CreateAsAdminAsync(NewOib());
        await PutInGroupAsync(created.Id, groupId);

        var detail = await trainer.GetFromJsonAsync<MemberDetail>($"/api/members/{created.Id}");

        Assert.Equal(created.FullName, detail!.FullName);   // the trainer does see the member...
        Assert.Null(detail.Oib);                            // ...but not the OIB
        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.PostAsJsonAsync("/api/members", ValidRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.PutAsJsonAsync($"/api/members/{created.Id}", ValidRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.PostAsJsonAsync($"/api/members/{created.Id}/leave", new LeaveRequest(null))).StatusCode);
    }

    [Fact]
    public async Task A_trainer_without_groups_sees_no_one()
    {
        var trainer = await UserWithRoleAsync(ClubRoles.Trainer);
        await CreateAsAdminAsync();

        var list = await trainer.GetFromJsonAsync<List<MemberSummary>>("/api/members");

        Assert.Empty(list!);
    }

    // ----- member and guardian --------------------------------------------------------------

    [Fact]
    public async Task A_member_sees_only_themself()
    {
        var admin = await AdminAsync();
        var own = await CreateAsAdminAsync();
        var other = await CreateAsAdminAsync();
        var email = NewEmail();
        var invitation = await (await admin.PostAsJsonAsync("/api/invitations",
            new CreateInvitationRequest(email, ClubRoles.Member, own.Id))).Content.ReadFromJsonAsync<CreateInvitationResponse>();
        var accepted = await fixture.CreateClient().PostAsJsonAsync("/api/auth/accept-invitation",
            new AcceptInvitationRequest(invitation!.Token!, Password, "Linked Member"));
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var client = await SignInAsync(email);

        var list = await client.GetFromJsonAsync<List<MemberSummary>>("/api/members");

        Assert.Equal(own.Id, Assert.Single(list!).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/members/{other.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/members", ValidRequest())).StatusCode);
    }

    [Fact]
    public async Task An_account_without_a_link_sees_no_one()
    {
        var client = await UserWithRoleAsync(ClubRoles.Member);
        await CreateAsAdminAsync();

        var list = await client.GetFromJsonAsync<List<MemberSummary>>("/api/members");

        Assert.Empty(list!);
    }

    // ----- clubs are separate ---------------------------------------------------------------

    [Fact]
    public async Task An_admin_of_another_club_cannot_see_or_change_this_clubs_members()
    {
        var created = await CreateAsAdminAsync();
        var otherClubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Other {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();
            return club.Id;
        });
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, otherClubId);
        var otherAdmin = await SignInAsync(email);

        var list = await otherAdmin.GetFromJsonAsync<List<MemberSummary>>("/api/members?includeLeft=true");

        Assert.DoesNotContain(list!, m => m.Id == created.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.GetAsync($"/api/members/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.PutAsJsonAsync($"/api/members/{created.Id}", ValidRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAdmin.PostAsJsonAsync($"/api/members/{created.Id}/leave", new LeaveRequest(null))).StatusCode);
    }
}
