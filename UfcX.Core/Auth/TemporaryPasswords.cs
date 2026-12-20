using System.Security.Cryptography;

namespace UfcX.Core.Auth;

/// <summary>
/// A one-time password an admin hands to someone who lost theirs. Random, easy to read out loud
/// (no 0/O, 1/l/I), and long enough to pass <see cref="PasswordRules"/>.
/// </summary>
public static class TemporaryPasswords
{
    public const int Length = 16;

    /// <summary>Letters and digits that cannot be mistaken for each other.</summary>
    public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    public static string Generate()
    {
        var chars = new char[Length];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];   // unbiased, unlike a modulo of random bytes
        return new string(chars);
    }
}
