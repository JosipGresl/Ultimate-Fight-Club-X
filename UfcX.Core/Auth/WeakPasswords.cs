namespace UfcX.Core.Auth;

/// <summary>
/// Passwords that are long enough but are the first thing anyone tries. This is what NIST recommends instead of
/// "one capital letter and one digit": length, plus a list of what is commonly used.
/// </summary>
public static class WeakPasswords
{
    /// <summary>Words that are weak also with digits or signs around them ("Lozinka2026!").</summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "password", "passwort", "lozinka", "mojalozinka", "zaporka", "qwerty", "qwertz", "qwertyuiop", "qwertzuiop",
        "asdfghjkl", "yxcvbnm", "zxcvbnm", "letmein", "welcome", "dobrodosli", "dobrodosao", "admin", "administrator",
        "iloveyou", "volimte", "ljubavi", "sunshine", "princess", "princeza", "football", "nogomet", "dinamo", "hajduk",
        "hrvatska", "croatia", "zagreb", "bjelovar", "trener", "trening", "clan", "test", "abc", "abcd", "abcdef",
        "ultimate", "ultimatefightclub", "ultimatefightclubx", "ultimatefight", "fightclub", "ufc", "ufcx", "ufcbjelovar"
    };

    private const string Sequences = "01234567890123456789 98765432109876543210 abcdefghijklmnopqrstuvwxyz qwertyuiop qwertzuiop asdfghjkl";

    /// <summary>True when the password should be refused. The e-mail, when known, must not be the password either.</summary>
    public static bool IsWeak(string password, string? email = null)
    {
        var text = password.Trim().ToLowerInvariant();
        if (text.Distinct().Count() < 5) return true;                 // aaaaaaaaaa, 1212121212
        if (Sequences.Contains(text)) return true;                    // 1234567890

        var letters = new string(text.Where(char.IsLetter).ToArray());
        if (letters.Length > 0 && Words.Contains(letters)) return true;
        for (var part = 1; part <= letters.Length / 2; part++)        // lozinkalozinka
            if (letters.Length % part == 0 && Words.Contains(letters[..part]) &&
                letters == string.Concat(Enumerable.Repeat(letters[..part], letters.Length / part))) return true;

        if (!string.IsNullOrWhiteSpace(email))
        {
            var address = email.Trim().ToLowerInvariant();
            var name = address.Split('@')[0];
            if (text == address) return true;
            if (name.Length >= 4 && text.Replace(name, "").Count(char.IsLetterOrDigit) < 5) return true;   // ana.horvat123
        }
        return false;
    }
}
