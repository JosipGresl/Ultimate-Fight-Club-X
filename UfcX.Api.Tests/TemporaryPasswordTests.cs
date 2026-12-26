using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UfcX.Api.Auth;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>A password an admin made must be changed before anything else works, and weak passwords are refused.</summary>
[Collection(ApiCollection.Name)]
public class TemporaryPasswordTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private async Task<LoginResponse> LoginAsync(string email, string password)
    {
        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private HttpClient With(LoginResponse login)
    {
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private async Task<(string Email, string Temporary)> NewResetAccountAsync()
    {
        var email = NewEmail();
        var id = await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);
        var admin = With(await LoginAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword));
        var reset = await (await admin.PostAsync($"/api/users/{id}/reset-password", null)).Content.ReadFromJsonAsync<PasswordResetResponse>();
        return (email, reset!.TemporaryPassword);
    }

    [Fact]
    public async Task With_a_temporary_password_only_changing_it_works()
    {
        var (email, temporary) = await NewResetAccountAsync();
        var login = await LoginAsync(email, temporary);
        var client = With(login);

        Assert.True(login.MustChangePassword);
        foreach (var path in new[] { "/api/me", "/api/members", "/api/groups", "/api/me/overview" })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);

        var renewed = (await (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(login.RefreshToken))).Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.True(renewed.MustChangePassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await With(renewed).GetAsync("/api/members")).StatusCode);   // renewing is no way around it

        var changed = await client.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(temporary, "a-brand-new-password"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var next = (await changed.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.False(next.MustChangePassword);
        Assert.Equal(HttpStatusCode.OK, (await With(next).GetAsync("/api/members")).StatusCode);
        Assert.False((await LoginAsync(email, "a-brand-new-password")).MustChangePassword);
    }

    [Fact]
    public async Task An_ordinary_account_is_not_asked_to_change_anything()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);

        var login = await LoginAsync(email, Password);

        Assert.False(login.MustChangePassword);
        Assert.Equal(HttpStatusCode.OK, (await With(login).GetAsync("/api/members")).StatusCode);
    }

    [Fact]
    public async Task A_common_password_and_the_own_address_are_refused()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);
        var client = With(await LoginAsync(email, Password));

        foreach (var weak in new[] { "1234567890", "Lozinka2026!", email })
        {
            var response = await client.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(Password, weak));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("newPassword", await response.Content.ReadAsStringAsync());
        }
        await LoginAsync(email, Password);
    }

    [Fact]
    public async Task A_name_that_is_too_long_is_a_message_and_not_a_server_error()
    {
        var admin = With(await LoginAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword));
        var invitation = await (await admin.PostAsJsonAsync("/api/invitations", new CreateInvitationRequest(NewEmail(), ClubRoles.Trainer, null)))
            .Content.ReadFromJsonAsync<CreateInvitationResponse>();

        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/accept-invitation",
            new AcceptInvitationRequest(invitation!.Token!, Password, new string('a', 201)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("displayName", await response.Content.ReadAsStringAsync());
    }
}
