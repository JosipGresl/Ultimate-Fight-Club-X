using System.Reflection;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.Services;

/// <summary>
/// The address of the API. It is a setting, not a constant, because the server is a different computer
/// for each person testing (and later a real address). It is only changed on the login screen, so a
/// token is never sent to an address other than the one it was issued by.
/// </summary>
public class ServerSettings
{
    private const string Key = "server_url";

#if DEBUG
    public const bool AllowHttp = true;     // testing against a PC on the home network
#else
    public const bool AllowHttp = false;    // a real server must be https
#endif

    public Uri? BaseUri { get; private set; }

    /// <summary>True when the app was built for one server (-p:ServerUrl=...). Members then never see or type an address,
    /// so nobody can talk them into signing in on a false one.</summary>
    public bool IsFixed { get; }

    public ServerSettings()
    {
        var builtIn = typeof(ServerSettings).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "ServerUrl")?.Value;
        if (!string.IsNullOrWhiteSpace(builtIn))
        {
            if (!ServerAddress.TryParse(builtIn, AllowHttp, out var fixedUri, out var problem))
                throw new InvalidOperationException($"ServerUrl '{builtIn}': {problem}");

            // An older version of the app may have been signed in to another server. That token is not for this one.
            var before = Preferences.Default.Get(Key, "");
            if (before != fixedUri!.ToString())
            {
                SecureStorage.Default.Remove(SecureTokenStore.Key);
                Preferences.Default.Set(Key, fixedUri.ToString());
            }
            BaseUri = fixedUri;
            IsFixed = true;
            return;
        }

        var saved = Preferences.Default.Get(Key, "");
        if (ServerAddress.TryParse(saved, AllowHttp, out var uri, out _))
            BaseUri = uri;
    }

    public string Text => BaseUri?.ToString().TrimEnd('/') ?? "";

    /// <summary>The address for the invitation message; empty when every copy of the app already knows it.</summary>
    public string ForInvitation => IsFixed ? "" : Text;

    public bool TrySet(string? typed, out string error)
    {
        if (IsFixed) { error = ""; return true; }

        if (!ServerAddress.TryParse(typed, AllowHttp, out var uri, out error))
            return false;

        BaseUri = uri;
        Preferences.Default.Set(Key, uri!.ToString());
        return true;
    }
}

/// <summary>
/// ApiClient asks for relative addresses ("api/me"). This puts the saved server in front of them at the
/// moment of sending, so the address can change without rebuilding the HttpClient.
/// </summary>
public class ServerAddressHandler(ServerSettings settings) : DelegatingHandler(new HttpClientHandler())
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (settings.BaseUri is null)
            throw new HttpRequestException("Server address is not set.");

        request.RequestUri = new Uri(settings.BaseUri, request.RequestUri!.PathAndQuery.TrimStart('/'));
        return base.SendAsync(request, ct);
    }
}
