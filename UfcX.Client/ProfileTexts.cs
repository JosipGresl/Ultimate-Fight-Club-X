using System.Globalization;

namespace UfcX.Client;

/// <summary>How serious a line on the member's screen is; the app maps it to a colour.</summary>
public enum Tone { Neutral, Good, Warning, Bad }

public record Display(string Text, Tone Tone);

/// <summary>
/// The Croatian lines the member's screens show, kept here (not in the view models) so they can be tested.
/// Dates are written dd.MM.yyyy. regardless of the phone's language settings.
/// </summary>
public static class ProfileTexts
{
    public static string Date(DateOnly date) => date.ToString("dd.MM.yyyy.", CultureInfo.InvariantCulture);

    public static string DateRange(DateOnly start, DateOnly? end) =>
        end is { } e && e != start ? $"{Date(start)} – {Date(e)}" : Date(start);

    /// <summary>"1 dan", "2 dana", "5 dana", "21 dan", "11 dana".</summary>
    public static string Days(int days) =>
        days % 10 == 1 && days % 100 != 11 ? $"{days} dan" : $"{days} dana";

    public static string Money(decimal amount, string? currency) =>
        amount.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',') + " " + (currency ?? "EUR");

    /// <summary>A date already ends in a dot, so a sentence ending with one must not get a second.</summary>
    private static string Sentence(string text) => text.EndsWith('.') ? text : text + ".";

    private static string Left(int? daysLeft) => daysLeft switch
    {
        null => "",
        0 => " (još samo danas)",
        var d => $" (još {Days(d.Value)})"
    };

    public static Display Membership(MeMembership m)
    {
        var due = m.AmountDue is { } amount ? $" Za platiti: {Money(amount, m.Currency)}." : "";

        return m.Standing switch
        {
            "Active" when m.PaidUntil is { } until => new(Sentence($"Članarina vrijedi do {Date(until)}{Left(m.DaysLeft)}") + due, Tone.Good),
            "ExpiringSoon" when m.PaidUntil is { } until => new(Sentence($"Članarina ističe {Date(until)}{Left(m.DaysLeft)}") + due, Tone.Warning),
            "Expired" when m.PaidUntil is { } until => new(Sentence($"Članarina je istekla {Date(until)}") + due, Tone.Bad),
            "None" => new($"Članarina još nije plaćena.{due}", Tone.Warning),
            _ => new($"Stanje članarine nije poznato.{due}", Tone.Neutral)
        };
    }

    public static Display Medical(MeMedical m) => m.Standing switch
    {
        "Active" when m.ValidUntil is { } until => new(Sentence($"Liječnički pregled vrijedi do {Date(until)}{Left(m.DaysLeft)}"), Tone.Good),
        "ExpiringSoon" when m.ValidUntil is { } until => new(Sentence($"Liječnički pregled ističe {Date(until)}{Left(m.DaysLeft)}"), Tone.Warning),
        "Expired" when m.ValidUntil is { } until => new(Sentence($"Liječnički pregled je istekao {Date(until)}"), Tone.Bad),
        "None" => new("Liječnički pregled nije evidentiran.", Tone.Warning),
        _ => new("Stanje liječničkog pregleda nije poznato.", Tone.Neutral)
    };

    public static Display Consent(MeConsent c) => c.Present
        ? new("Suglasnost je dana.", Tone.Good)
        : new("Nedostaje potpisana suglasnost.", Tone.Warning);

    public static string CompetitionPhase(string phase) => phase switch
    {
        "RegistrationOpen" => "Prijave otvorene",
        "RegistrationClosed" => "Prijave zatvorene",
        "InProgress" => "U tijeku",
        "Finished" => "Završeno",
        _ => ""
    };

    public static string EntryStatus(string status) => status switch
    {
        "registered" => "Prijavljen/a",
        "withdrawn" => "Odustao/la",
        "competed" => "Nastupio/la",
        _ => ""
    };

    /// <summary>Category, place and note of one entry, for example "-80 kg · 2. mjesto · Finale izgubljeno".</summary>
    public static string Result(string? category, short? placement, string? note)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(category)) parts.Add(category.Trim());
        if (placement is { } p) parts.Add($"{p}. mjesto");
        if (!string.IsNullOrWhiteSpace(note)) parts.Add(note.Trim());
        return string.Join(" · ", parts);
    }
}

/// <summary>A link from the server is only opened if it is a plain https address.</summary>
public static class SafeLink
{
    public const int MaxLength = 500;

    public static bool TryGet(string? url, out Uri? uri)
    {
        uri = null;
        var text = url?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength) return false;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(parsed.Host)
            || !string.IsNullOrEmpty(parsed.UserInfo))
            return false;

        uri = parsed;
        return true;
    }
}

public record CompetitionInfo(
    long Id, string Name, string? Location, DateOnly StartsOn, DateOnly? EndsOn, DateOnly? RegistrationDeadline,
    string? Description, string? ExternalUrl, long? SportId, bool IsPublished, string Phase);

public record MemberCompetitionInfo(
    long CompetitionId, string Name, DateOnly StartsOn, string Status, string? Category, short? Placement, string? ResultNote);

/// <summary>The reads the member's screens need, as typed calls on top of ApiClient.</summary>
public static class MemberApi
{
    public static Task<List<CompetitionInfo>> GetCompetitionsAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<List<CompetitionInfo>>("api/competitions", ct);

    public static Task<List<MemberCompetitionInfo>> GetMemberCompetitionsAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.GetAsync<List<MemberCompetitionInfo>>($"api/members/{memberId}/competitions", ct);
}
