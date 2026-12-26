using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>Staying signed in with a refresh token, and ending sign-ins at once when something changes.</summary>
[Collection(ApiCollection.Name)]
public class SessionTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";
    private const string NewPassword = "a-brand-new-password";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private async Task<LoginResponse> LoginAsync(string email, string password = Password)
    {
        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private HttpClient With(string accessToken)
    {
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<HttpStatusCode> MeAsync(string accessToken) => (await With(accessToken).GetAsync("/api/me")).StatusCode;

    private Task<HttpResponseMessage> RefreshAsync(string? token) =>
        fixture.CreateClient().PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(token));

    private async Task<(long Id, string Email)> NewUserAsync(string role = ClubRoles.Trainer)
    {
        var email = NewEmail();
        return (await fixture.AddUserAsync(email, Password, role), email);
    }

    [Fact]
    public async Task A_refresh_token_gives_a_new_pair_that_works()
    {
        var (_, email) = await NewUserAsync();
        var login = await LoginAsync(email);

        var response = await RefreshAsync(login.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var next = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.NotEqual(login.RefreshToken, next.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(next.AccessToken));
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(next.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Only_the_hash_of_a_refresh_token_is_stored()
    {
        var (id, email) = await NewUserAsync();
        var login = await LoginAsync(email);

        var stored = await fixture.WithDbAsync(async db => await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == id));

        Assert.Equal(OpaqueTokens.Hash(login.RefreshToken), stored.TokenHash);
    }

    [Fact]
    public async Task Nonsense_nothing_and_an_expired_token_are_refused()
    {
        var (id, email) = await NewUserAsync();
        var login = await LoginAsync(email);
        await fixture.WithDbAsync(async db =>
        {
            var past = DateTimeOffset.UtcNow.AddDays(-31);
            await db.RefreshTokens.Where(t => t.UserId == id).ExecuteUpdateAsync(s => s
                .SetProperty(t => t.CreatedAt, past).SetProperty(t => t.ExpiresAt, past.AddDays(30)));
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(login.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync("nonsense")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(login.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Using_an_old_token_again_right_away_is_a_retry_but_later_it_ends_the_whole_sign_in()
    {
        var (id, email) = await NewUserAsync();
        var first = await LoginAsync(email);
        var second = (await (await RefreshAsync(first.RefreshToken)).Content.ReadFromJsonAsync<LoginResponse>())!;

        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(first.RefreshToken)).StatusCode);   // the answer got lost on the way

        await fixture.WithDbAsync(async db =>
        {
            var earlier = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.RefreshTokens.Where(t => t.UserId == id && t.UsedAt != null).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, (DateTimeOffset?)earlier));
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(first.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(second.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_this_phone_and_leaves_the_other_one()
    {
        var (_, email) = await NewUserAsync();
        var phone = await LoginAsync(email);
        var tablet = await LoginAsync(email);

        var logout = await fixture.CreateClient().PostAsJsonAsync("/api/auth/logout", new RefreshRequest(phone.RefreshToken));

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(phone.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(tablet.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_throws_everyone_else_out_and_keeps_this_phone()
    {
        var (_, email) = await NewUserAsync();
        var thief = await LoginAsync(email);
        var owner = await LoginAsync(email);

        var response = await With(owner.AccessToken).PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(Password, NewPassword));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var next = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.Equal(HttpStatusCode.OK, await MeAsync(next.AccessToken));
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(next.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(thief.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(thief.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(owner.AccessToken));
    }

    [Fact]
    public async Task A_reset_and_a_deactivation_end_every_sign_in_and_activating_does_not_bring_them_back()
    {
        var admin = With((await LoginAsync(ApiFixture.AdminEmail, ApiFixture.AdminPassword)).AccessToken);
        var (resetId, resetEmail) = await NewUserAsync();
        var (offId, offEmail) = await NewUserAsync();
        var reset = await LoginAsync(resetEmail);
        var off = await LoginAsync(offEmail);

        await admin.PostAsync($"/api/users/{resetId}/reset-password", null);
        await admin.PostAsync($"/api/users/{offId}/deactivate", null);
        await admin.PostAsync($"/api/users/{offId}/activate", null);

        foreach (var old in new[] { reset, off })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(old.AccessToken));
            Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(old.RefreshToken)).StatusCode);
        }
        await LoginAsync(offEmail);
    }

    [Fact]
    public async Task A_role_that_is_taken_away_stops_the_token_at_once_and_the_next_one_is_without_it()
    {
        var (id, email) = await NewUserAsync(ClubRoles.Admin);
        await fixture.WithDbAsync(async db =>
        {
            db.ClubUserRoles.Add(new ClubUserRole { ClubId = fixture.ClubId, UserId = id, Role = ClubRoles.Trainer });
            await db.SaveChangesAsync();
        });
        var login = await LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await With(login.AccessToken).GetAsync("/api/users")).StatusCode);

        await fixture.WithDbAsync(async db =>
        {
            await db.ClubUserRoles.Where(r => r.UserId == id && r.Role == ClubRoles.Admin).ExecuteDeleteAsync();
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await With(login.AccessToken).GetAsync("/api/users")).StatusCode);
        var next = (await (await RefreshAsync(login.RefreshToken)).Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.Equal(new[] { ClubRoles.Trainer }, next.User.Roles.ToArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await With(next.AccessToken).GetAsync("/api/users")).StatusCode);
    }
}
