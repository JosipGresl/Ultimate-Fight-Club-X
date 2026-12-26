using System.Security.Cryptography;
using System.Text;

namespace UfcX.Core.Auth;

/// <summary>
/// A long random secret that means nothing by itself (a refresh token). The server keeps only its SHA-256 hash, so a
/// leaked database gives nobody a working token. A fast hash is enough here: 256 random bits cannot be guessed.
/// </summary>
public static class OpaqueTokens
{
    public static (string Token, string Hash) Generate()
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return (token, Hash(token));
    }

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public enum RefreshOutcome
{
    /// <summary>Give a new pair of tokens.</summary>
    Accept,
    /// <summary>Unknown or expired: the person signs in again.</summary>
    Refuse,
    /// <summary>A token that was already used some time ago: someone has a copy. The whole family stops working.</summary>
    Stolen
}

public static class RefreshRules
{
    /// <summary>
    /// On a bad connection the app may not receive the answer and ask again with the same token. That is not theft, so
    /// a used token is still accepted for a moment.
    /// </summary>
    public static readonly TimeSpan RetryWindow = TimeSpan.FromSeconds(60);

    public static RefreshOutcome Check(DateTimeOffset now, DateTimeOffset expiresAt, DateTimeOffset? usedAt)
    {
        if (usedAt is { } used && now - used > RetryWindow) return RefreshOutcome.Stolen;
        return now >= expiresAt ? RefreshOutcome.Refuse : RefreshOutcome.Accept;
    }
}
