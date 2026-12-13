using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UfcX.Core.Auth;

namespace UfcX.Core.Payments;

public enum SignatureResult
{
    Valid,
    Missing,
    Malformed,
    Expired,
    Mismatch
}

/// <summary>
/// Proves that a webhook really comes from the payment provider. The provider signs "timestamp.body" with a
/// secret that only it and the server know (HMAC-SHA256) and sends "t=timestamp,v1=signature". An old
/// timestamp is refused, so a captured request cannot be sent again later.
/// </summary>
public static class WebhookSignature
{
    public const int ToleranceSeconds = 300;

    public static string Compute(string secret, long timestamp, string body)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        var data = Encoding.UTF8.GetBytes($"{timestamp}.{body}");
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, data));
    }

    public static string Header(string secret, long timestamp, string body) =>
        $"t={timestamp},v1={Compute(secret, timestamp, body)}";

    public static SignatureResult Verify(
        string secret, string? header, string body, DateTimeOffset now, int toleranceSeconds = ToleranceSeconds)
    {
        if (string.IsNullOrWhiteSpace(header)) return SignatureResult.Missing;

        long? timestamp = null;
        var signatures = new List<string>();
        foreach (var part in header.Split(','))
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2) continue;
            var name = pair[0].Trim();
            var value = pair[1].Trim();
            if (name == "t" && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var t)) timestamp = t;
            else if (name == "v1") signatures.Add(value);
        }
        if (timestamp is null || signatures.Count == 0) return SignatureResult.Malformed;

        var expected = Encoding.ASCII.GetBytes(Compute(secret, timestamp.Value, body));
        // Constant-time comparison: how long it takes must not reveal how much of the signature was right.
        var matches = signatures.Any(s => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(s), expected));
        if (!matches) return SignatureResult.Mismatch;

        return Math.Abs(now.ToUnixTimeSeconds() - timestamp.Value) > toleranceSeconds
            ? SignatureResult.Expired
            : SignatureResult.Valid;
    }
}

public enum PaymentOutcome
{
    Ignore,
    Succeeded,
    Failed,
    Cancelled
}

public static class PaymentRules
{
    public const string Pending = "pending";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
    public const string Refunded = "refunded";

    /// <summary>A payment that was started but never finished stops blocking a new attempt after this long.</summary>
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(30);

    private static readonly CultureInfo Croatian = new("hr-HR");

    public static bool CanMove(string from, string to) => (from, to) switch
    {
        (Pending, Succeeded or Failed or Cancelled) => true,
        (Succeeded, Refunded) => true,
        _ => false
    };

    public static PaymentOutcome OutcomeOf(string? eventType) => eventType switch
    {
        "payment.succeeded" => PaymentOutcome.Succeeded,
        "payment.failed" => PaymentOutcome.Failed,
        "payment.cancelled" => PaymentOutcome.Cancelled,
        _ => PaymentOutcome.Ignore
    };

    /// <summary>Providers count in the smallest unit (cents), so 50.00 EUR is 5000.</summary>
    public static long ToMinorUnits(decimal amount) => (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>What was paid must be exactly what was asked for, in the same currency.</summary>
    public static bool AmountMatches(decimal expectedAmount, string expectedCurrency, long? paidMinorUnits, string? paidCurrency) =>
        paidMinorUnits == ToMinorUnits(expectedAmount) &&
        string.Equals(paidCurrency, expectedCurrency, StringComparison.OrdinalIgnoreCase);

    /// <summary>Only an account linked to the member (the member or a guardian) pays online; everyone else sees nothing.</summary>
    public static bool CanStartCheckout(IEnumerable<string> roles, bool linkedToMember) =>
        linkedToMember && roles.Any(r => r is ClubRoles.Member or ClubRoles.Guardian);

    public static bool IsStale(DateTimeOffset createdAt, DateTimeOffset now) => now - createdAt > PendingLifetime;

    /// <summary>Where the provider sends the person back: an https page or the app's own link.</summary>
    public static bool IsSafeReturnUrl(string? url) =>
        url is { Length: > 0 and <= 500 } &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        (uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(uri.Host) || uri.Scheme == "ufcx");

    /// <summary>The text on the payment page; it names the period, not the person.</summary>
    public static string Describe(DateOnly validFrom, DateOnly validUntil) =>
        $"Članarina {validFrom.ToString("dd.MM.yyyy.", Croatian)} – {validUntil.ToString("dd.MM.yyyy.", Croatian)}";

    public static (string Title, string Body) SucceededText(string memberName, decimal amount, string currency) =>
        ("Plaćanje uspjelo", $"Članarina za člana {memberName} je plaćena ({amount.ToString("0.00", Croatian)} {currency}).");

    public static (string Title, string Body) FailedText(string memberName) =>
        ("Plaćanje nije uspjelo", $"Plaćanje članarine za člana {memberName} nije uspjelo. Možeš pokušati ponovno.");
}
