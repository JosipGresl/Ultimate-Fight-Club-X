using System.Net;

namespace UfcX.Client;

/// <summary>
/// Anything that went wrong when talking to the server, with a message that can be shown to the person as it is.
/// Status is 0 when the server could not be reached at all.
/// </summary>
public class ApiException(HttpStatusCode status, string message, IReadOnlyDictionary<string, string[]>? fieldErrors = null)
    : Exception(message)
{
    public HttpStatusCode Status { get; } = status;

    /// <summary>Messages per field for a refused form (400), keyed by the field name the server uses.</summary>
    public IReadOnlyDictionary<string, string[]> FieldErrors { get; } = fieldErrors ?? new Dictionary<string, string[]>();

    public bool IsUnauthorized => Status == HttpStatusCode.Unauthorized;
    public bool IsNotReachable => (int)Status == 0;
}

public static class ErrorMessages
{
    public const string NotReachable = "Nije moguće spojiti se na poslužitelj. Provjeri internetsku vezu i adresu poslužitelja.";
    public const string SessionExpired = "Sesija je istekla. Prijavi se ponovno.";

    /// <summary>The text for a status when the server gave no better one.</summary>
    public static string ForStatus(HttpStatusCode status) => (int)status switch
    {
        400 => "Podaci nisu ispravni.",
        401 => "Prijava nije uspjela ili je sesija istekla.",
        403 => "Nemaš pravo na ovu radnju.",
        404 => "Traženo nije pronađeno.",
        409 => "Radnja se sukobljava s trenutnim stanjem.",
        429 => "Previše pokušaja. Pričekaj malo pa pokušaj ponovno.",
        503 => "Ova mogućnost trenutno nije omogućena.",
        >= 500 => "Poslužitelj trenutno ne radi. Pokušaj ponovno kasnije.",
        _ => "Nešto je pošlo po zlu."
    };
}
