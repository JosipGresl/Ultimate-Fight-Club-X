using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Setup;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

[Collection(ApiCollection.Name)]
public class AdminCommandTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";

    private async Task<(int Code, string Text)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var code = await AdminCommands.RunAsync(args, fixture.Services, output);
        return (code, output.ToString());
    }

    private static string PasswordIn(string text) =>
        text.Split('\n').Single(l => l.StartsWith("Privremena lozinka: ")).Split(": ")[1].Trim();

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, null));

    [Fact]
    public void Only_known_commands_stop_the_server_from_starting()
    {
        Assert.True(AdminCommands.IsCommand(["create-admin", "--email", "a@b.hr"]));
        Assert.False(AdminCommands.IsCommand([]));
        Assert.False(AdminCommands.IsCommand(["--urls", "http://0.0.0.0:5009"]));
    }

    [Fact]
    public void Options_are_read_and_a_missing_value_is_nothing()
    {
        string[] args = ["create-admin", "--email", "a@b.hr", "--name", "Ana Horvat", "--club"];
        Assert.Equal("a@b.hr", AdminCommands.Option(args, "email"));
        Assert.Equal("Ana Horvat", AdminCommands.Option(args, "name"));
        Assert.Null(AdminCommands.Option(args, "club"));
        Assert.Null(AdminCommands.Option(["create-admin", "--email", "--name", "Ana"], "email"));
    }

    [Fact]
    public async Task While_there_is_an_admin_no_other_can_be_made_from_the_command_line()
    {
        var email = NewEmail();

        var (code, _) = await RunAsync("create-admin", "--email", email, "--name", "Ana", "--club", "Other");

        Assert.Equal(1, code);
        Assert.False(await fixture.WithDbAsync(async db => await db.AppUsers.AnyAsync(u => u.Email == email)));
    }

    [Fact]
    public async Task Missing_or_wrong_options_are_refused()
    {
        Assert.Equal(1, (await RunAsync("create-admin")).Code);
        Assert.Equal(1, (await RunAsync("create-admin", "--email", "not-an-address", "--name", "Ana", "--club", "Klub")).Code);
        Assert.Equal(1, (await RunAsync("reset-admin")).Code);
    }

    [Fact]
    public async Task An_admin_who_lost_the_password_gets_a_temporary_one_and_old_sign_ins_end()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Admin);
        var old = (await (await LoginAsync(email, Password)).Content.ReadFromJsonAsync<LoginResponse>())!;

        var (code, text) = await RunAsync("reset-admin", "--email", email.ToUpperInvariant());

        Assert.Equal(0, code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, Password)).StatusCode);
        var login = (await (await LoginAsync(email, PasswordIn(text))).Content.ReadFromJsonAsync<LoginResponse>())!;
        Assert.True(login.MustChangePassword);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.CreateClient().PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(old.RefreshToken))).StatusCode);
    }

    [Fact]
    public async Task The_command_does_not_touch_accounts_that_are_not_admins()
    {
        var email = NewEmail();
        await fixture.AddUserAsync(email, Password, ClubRoles.Trainer);

        Assert.Equal(1, (await RunAsync("reset-admin", "--email", email)).Code);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, Password)).StatusCode);
    }
}
