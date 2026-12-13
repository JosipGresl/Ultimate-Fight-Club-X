using UfcX.Client;

namespace UfcX.Tests;

public class ServerAddressTests
{
    [Theory]
    [InlineData("https://club.example.com", "https://club.example.com/")]
    [InlineData("  https://club.example.com/  ", "https://club.example.com/")]
    [InlineData("club.example.com", "https://club.example.com/")]
    [InlineData("https://club.example.com:8443", "https://club.example.com:8443/")]
    [InlineData("https://club.example.com/api/auth?x=1#top", "https://club.example.com/")]
    [InlineData("HTTPS://Club.Example.com", "https://club.example.com/")]
    public void A_valid_https_address_is_reduced_to_scheme_host_and_port(string typed, string expected)
    {
        Assert.True(ServerAddress.TryParse(typed, allowHttp: false, out var uri, out var error));
        Assert.Equal(expected, uri!.ToString());
        Assert.Equal("", error);
    }

    [Fact]
    public void Plain_http_is_refused_unless_allowed()
    {
        Assert.False(ServerAddress.TryParse("http://192.168.1.5:5009", allowHttp: false, out var uri, out var error));
        Assert.Null(uri);
        Assert.Equal(ServerAddress.NeedsHttps, error);

        Assert.True(ServerAddress.TryParse("http://192.168.1.5:5009", allowHttp: true, out var allowed, out _));
        Assert.Equal("http://192.168.1.5:5009/", allowed!.ToString());
    }

    [Fact]
    public void An_address_typed_without_a_scheme_never_becomes_http()
    {
        Assert.True(ServerAddress.TryParse("192.168.1.5:5009", allowHttp: true, out var uri, out _));
        Assert.Equal("https", uri!.Scheme);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void An_empty_address_asks_for_one(string? typed)
    {
        Assert.False(ServerAddress.TryParse(typed, allowHttp: true, out var uri, out var error));
        Assert.Null(uri);
        Assert.Equal(ServerAddress.NeedsAddress, error);
    }

    [Theory]
    [InlineData("ftp://club.example.com")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript://x")]
    [InlineData("https://")]
    [InlineData("not an address")]
    [InlineData("https://user:secret@club.example.com")]
    [InlineData("https://user@club.example.com")]
    public void Anything_that_is_not_a_plain_web_address_is_refused(string typed)
    {
        Assert.False(ServerAddress.TryParse(typed, allowHttp: true, out var uri, out var error));
        Assert.Null(uri);
        Assert.Equal(ServerAddress.NotAnAddress, error);
    }
}

public class StaffRolesTests
{
    [Theory]
    [InlineData("admin")]
    [InlineData("trainer")]
    [InlineData("Admin")]
    [InlineData("TRAINER")]
    public void Admins_and_trainers_are_staff(string role) =>
        Assert.True(StaffRoles.IsStaff(new[] { "member", role }));

    [Theory]
    [InlineData("member")]
    [InlineData("guardian")]
    [InlineData("administrator")]
    [InlineData("")]
    public void Members_and_guardians_are_not_staff(string role) =>
        Assert.False(StaffRoles.IsStaff(new[] { role }));

    [Fact]
    public void Nobody_with_no_roles_is_staff()
    {
        Assert.False(StaffRoles.IsStaff(new string[0]));
        Assert.False(StaffRoles.IsStaff(null));
    }
}
