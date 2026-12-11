using System.Security.Cryptography;
using System.Text;

namespace UfcX.Core.Auth;

/// <summary>
/// The invitation token is shown once (in the link). Only its SHA-256 hash is stored,
/// so a database leak does not give usable invitation links.
/// </summary>
public static class InvitationTokens
{
    public static (string Token, string Hash) Generate()
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));   // 256 bits -> 43 chars
        return (token, Hash(token));
    }

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
