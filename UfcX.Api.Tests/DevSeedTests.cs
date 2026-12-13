using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using UfcX.Core.Auth;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Me;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class DevSeedTests(ApiFixture fixture)
{
    private static HttpClient AsSeeding(ApiFixture fixture) =>
        fixture.WithWebHostBuilder(b => b.UseSetting(DevSeed.ConfigKey, "true")).CreateClient();

    private static async Task<LoginResponse> LoginAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, DevSeed.Password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return login;
    }

    [Fact]
    public async Task Starting_with_the_seed_on_creates_accounts_that_can_sign_in()
    {
        var client = AsSeeding(fixture);

        var admin = await LoginAsync(client, DevSeed.AdminEmail);
        Assert.Contains("admin", admin.User.Roles);

        var trainer = await LoginAsync(AsSeeding(fixture), DevSeed.TrainerEmail);
        Assert.Contains("trainer", trainer.User.Roles);

        var memberClient = AsSeeding(fixture);
        var member = await LoginAsync(memberClient, DevSeed.MemberEmail);
        Assert.Contains("member", member.User.Roles);

        var overview = (await memberClient.GetFromJsonAsync<OverviewResponse>("/api/me/overview"))!;
        Assert.Equal("Marko Demo", Assert.Single(overview.Members).FullName);
    }

    [Fact]
    public async Task Starting_again_does_not_add_the_demo_data_a_second_time()
    {
        AsSeeding(fixture);
        AsSeeding(fixture);

        var (users, clubs) = await fixture.WithDbAsync(async db =>
            (await db.AppUsers.CountAsync(u => u.Email == DevSeed.AdminEmail),
             await db.Clubs.CountAsync(c => c.Name == DevSeed.ClubName)));

        Assert.Equal(1, users);
        Assert.Equal(1, clubs);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void The_api_refuses_to_start_with_the_seed_on_outside_development(string environment)
    {
        var factory = fixture.WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting(DevSeed.ConfigKey, "true");
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(DevSeed.ConfigKey, error.ToString());
    }

    private async Task<string> AddAccountWithPlaceholderHashAsync()
    {
        var email = $"placeholder-{Guid.NewGuid():N}@example.test";
        var id = await fixture.AddUserAsync(email, "irrelevant-password", ClubRoles.Member);
        await fixture.WithDbAsync(async db =>
            await db.AppUsers.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, "DEMO-NOT-A-REAL-HASH")));
        return email;
    }

    [Fact]
    public async Task An_account_with_a_placeholder_hash_is_a_failed_login_not_a_server_error()
    {
        var email = await AddAccountWithPlaceholderHashAsync();

        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, DevSeed.Password, null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Starting_with_the_seed_on_gives_accounts_from_demo_data_sql_the_demo_password()
    {
        var email = await AddAccountWithPlaceholderHashAsync();
        var client = AsSeeding(fixture);

        await LoginAsync(client, email);
    }

    [Fact]
    public async Task Without_the_setting_nothing_is_seeded_at_start()
    {
        var before = await fixture.WithDbAsync(db => db.AppUsers.CountAsync());

        fixture.CreateClient();

        var after = await fixture.WithDbAsync(db => db.AppUsers.CountAsync());
        Assert.Equal(before, after);
    }
}
