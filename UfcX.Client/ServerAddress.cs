namespace UfcX.Client;

/// <summary>
/// Turns what a person types as the server address into the one address the app will talk to.
/// The token is sent to this address with every call, so it is checked strictly: no logins in the
/// address, no schemes other than http(s), and plain http only where the caller allows it (debug builds).
/// </summary>
public static class ServerAddress
{
    public const string NeedsAddress = "Upiši adresu poslužitelja.";
    public const string NotAnAddress = "Adresa nije ispravna. Primjer: https://moj-server.hr";
    public const string NeedsHttps = "Adresa mora počinjati s https://.";

    public static bool TryParse(string? input, bool allowHttp, out Uri? baseUri, out string error)
    {
        baseUri = null;
        error = "";

        var text = input?.Trim() ?? "";
        if (text.Length == 0) { error = NeedsAddress; return false; }

        if (!text.Contains("://")) text = "https://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            error = NotAnAddress;
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !allowHttp) { error = NeedsHttps; return false; }

        // Only where the server is; a path, query or fragment the person pasted along is dropped.
        baseUri = new UriBuilder(uri.Scheme, uri.Host, uri.Port) { Path = "/" }.Uri;
        return true;
    }
}

/// <summary>Which signed-in people get the staff screens (members, groups, fees) and which get their own profile.</summary>
public static class StaffRoles
{
    public static bool IsStaff(IEnumerable<string>? roles) =>
        roles is not null && roles.Any(r =>
            string.Equals(r, "admin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r, "trainer", StringComparison.OrdinalIgnoreCase));
}
