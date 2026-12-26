using System.Net;
using System.Net.Http.Json;
using UfcX.Api.Auth;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class LoginThrottleTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));

    [Fact]
    public async Task After_five_wrong_passwords_even_the_right_one_has_to_wait()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "wrong-password")).StatusCode);
        var blocked = await LoginAsync(email, Password);

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.RetryAfter!.Delta > TimeSpan.FromMinutes(14));
        Assert.Contains("Previše neuspjelih prijava", (await blocked.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["title"].ToString());
    }

    [Fact]
    public async Task An_account_that_does_not_exist_answers_the_same()
    {
        var email = NewEmail();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, "wrong-password")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(email, "wrong-password")).StatusCode);
    }

    [Fact]
    public async Task The_right_password_starts_the_count_again()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 4; i++) await LoginAsync(email, "wrong-password");
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, Password)).StatusCode);
        }
    }

    [Fact]
    public void Trusted_networks_are_read_and_a_mistake_stops_the_server()
    {
        Assert.Empty(ProxySetup.Parse(null));
        Assert.Equal(2, ProxySetup.Parse("172.30.0.0/24, 10.0.0.5/32").Count);
        Assert.Throws<InvalidOperationException>(() => ProxySetup.Parse("172.30.0.0/24, caddy"));
    }
}
