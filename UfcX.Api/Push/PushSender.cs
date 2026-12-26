using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using UfcX.Api.Domain;

namespace UfcX.Api.Push;

public enum PushResult { Sent, DeviceGone }

public interface IPushSender
{
    bool Supports(string platform);
    /// <summary>Throws when the message should be tried again later.</summary>
    Task<PushResult> SendAsync(string platform, string token, string title, string body, CancellationToken ct);
}

/// <summary>Talks to FCM (Android) and APNs (iOS) over plain HTTPS.</summary>
public sealed class PushSender : IPushSender, IDisposable
{
    private readonly PushOptions _options;
    private readonly TimeProvider _time;
    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private readonly SigningCredentials? _fcmKey;
    private readonly string _fcmProject = "", _fcmEmail = "", _fcmTokenUri = "";
    private readonly SigningCredentials? _apnsKey;

    // Both services hand out, or accept, a signed token for about an hour.
    private (string Value, DateTimeOffset Until) _fcmAccess, _apnsAccess;

    public PushSender(IOptions<PushOptions> options, IHostEnvironment environment, TimeProvider time)
    {
        _options = options.Value;
        _time = time;

        if (_options.FcmServiceAccountFile.Length > 0)
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(environment.ContentRootPath, _options.FcmServiceAccountFile)));
            var root = file.RootElement;
            _fcmProject = root.GetProperty("project_id").GetString()!;
            _fcmEmail = root.GetProperty("client_email").GetString()!;
            _fcmTokenUri = root.GetProperty("token_uri").GetString()!;
            var rsa = RSA.Create();
            rsa.ImportFromPem(root.GetProperty("private_key").GetString());
            _fcmKey = new SigningCredentials(
                new RsaSecurityKey(rsa) { KeyId = root.GetProperty("private_key_id").GetString() }, SecurityAlgorithms.RsaSha256);
        }

        if (_options.ApnsKeyFile.Length > 0)
        {
            if (_options.ApnsKeyId.Length == 0 || _options.ApnsTeamId.Length == 0)
                throw new InvalidOperationException("Push:ApnsKeyId and Push:ApnsTeamId are needed with Push:ApnsKeyFile.");
            var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(File.ReadAllText(Path.Combine(environment.ContentRootPath, _options.ApnsKeyFile)));
            _apnsKey = new SigningCredentials(
                new ECDsaSecurityKey(ecdsa) { KeyId = _options.ApnsKeyId }, SecurityAlgorithms.EcdsaSha256);
        }
    }

    public bool Supports(string platform) =>
        (platform == PushPlatforms.Android && _fcmKey is not null) || (platform == PushPlatforms.Ios && _apnsKey is not null);

    public Task<PushResult> SendAsync(string platform, string token, string title, string body, CancellationToken ct) =>
        platform == PushPlatforms.Ios ? SendApnsAsync(token, title, body, ct) : SendFcmAsync(token, title, body, ct);

    private async Task<PushResult> SendFcmAsync(string token, string title, string body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://fcm.googleapis.com/v1/projects/{_fcmProject}/messages:send")
        {
            Content = JsonContent.Create(new
            {
                message = new
                {
                    token,
                    notification = new { title, body },
                    android = new { priority = "high", notification = new { channel_id = "ufcx" } }
                }
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await FcmAccessTokenAsync(ct));

        using var response = await _http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return PushResult.Sent;
        var error = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode == HttpStatusCode.NotFound && error.Contains("UNREGISTERED")) return PushResult.DeviceGone;
        throw new HttpRequestException($"FCM answered {(int)response.StatusCode}.");
    }

    private async Task<string> FcmAccessTokenAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (now < _fcmAccess.Until) return _fcmAccess.Value;

        var assertion = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _fcmEmail,
            Audience = _fcmTokenUri,
            IssuedAt = now.UtcDateTime,
            Expires = now.AddMinutes(60).UtcDateTime,
            Claims = new Dictionary<string, object> { ["scope"] = "https://www.googleapis.com/auth/firebase.messaging" },
            SigningCredentials = _fcmKey
        });
        using var response = await _http.PostAsync(_fcmTokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
            ["assertion"] = assertion
        }), ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        _fcmAccess = (json.RootElement.GetProperty("access_token").GetString()!, now.AddMinutes(50));
        return _fcmAccess.Value;
    }

    private async Task<PushResult> SendApnsAsync(string token, string title, string body, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (now >= _apnsAccess.Until)
        {
            var jwt = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = _options.ApnsTeamId,
                IssuedAt = now.UtcDateTime,
                SigningCredentials = _apnsKey
            });
            _apnsAccess = (jwt, now.AddMinutes(40));   // Apple refuses both older than 60 and renewed too often
        }

        var host = _options.ApnsSandbox ? "api.sandbox.push.apple.com" : "api.push.apple.com";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{host}/3/device/{token}")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = JsonContent.Create(new { aps = new { alert = new { title, body }, sound = "default" } })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("bearer", _apnsAccess.Value);
        request.Headers.Add("apns-topic", _options.ApnsBundleId);
        request.Headers.Add("apns-push-type", "alert");

        using var response = await _http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return PushResult.Sent;
        var error = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode == HttpStatusCode.Gone || error.Contains("BadDeviceToken")) return PushResult.DeviceGone;
        throw new HttpRequestException($"APNs answered {(int)response.StatusCode}.");
    }

    public void Dispose() => _http.Dispose();
}
