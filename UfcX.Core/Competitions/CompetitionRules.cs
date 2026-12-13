using UfcX.Core.Auth;
using UfcX.Core.Fees;

namespace UfcX.Core.Competitions;

/// <summary>
/// Registration for a competition happens on Smoothcomp, not here. The club only keeps a list of
/// competitions (with a link to the event page), who from the club takes part, and the results.
/// </summary>
public static class CompetitionAccess
{
    /// <summary>Admin and trainers create competitions, enter members and write results.</summary>
    public static bool CanManage(IEnumerable<string> roles) =>
        roles.Contains(ClubRoles.Admin) || roles.Contains(ClubRoles.Trainer);
}

public enum CompetitionPhase
{
    RegistrationOpen,
    RegistrationClosed,
    InProgress,
    Finished
}

public static class CompetitionRules
{
    public const int MaxNameLength = 200;
    public const int MaxUrlLength = 500;

    public static CompetitionPhase Phase(DateOnly today, DateOnly startsOn, DateOnly? endsOn, DateOnly? registrationDeadline)
    {
        if ((endsOn ?? startsOn) < today) return CompetitionPhase.Finished;
        if (startsOn <= today) return CompetitionPhase.InProgress;
        if (registrationDeadline is { } deadline && deadline < today) return CompetitionPhase.RegistrationClosed;
        return CompetitionPhase.RegistrationOpen;
    }

    /// <summary>Field name to messages; empty when everything is fine.</summary>
    public static Dictionary<string, string[]> Validate(
        string? name, DateOnly startsOn, DateOnly? endsOn, DateOnly? registrationDeadline, string? externalUrl)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
            errors["name"] = [$"Naziv je obavezan (najviše {MaxNameLength} znakova)."];
        if (endsOn is { } end && end < startsOn)
            errors["endsOn"] = ["Kraj ne može biti prije početka."];
        if (registrationDeadline is { } deadline && deadline > startsOn)
            errors["registrationDeadline"] = ["Rok prijave ne može biti nakon početka."];
        if (!string.IsNullOrWhiteSpace(externalUrl) && !IsSafeUrl(externalUrl.Trim()))
            errors["externalUrl"] = ["Poveznica mora biti puna https adresa (najviše 500 znakova)."];

        return errors;
    }

    /// <summary>
    /// The link is shown in the app and opened by members, so only a plain https address is accepted:
    /// no javascript: or http: links, and no user name or password inside the address.
    /// </summary>
    public static bool IsSafeUrl(string url) =>
        url.Length <= MaxUrlLength &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        !string.IsNullOrEmpty(uri.Host);
}

public static class EntryRules
{
    public const string Registered = "registered";
    public const string Withdrawn = "withdrawn";
    public const string Competed = "competed";

    public const int MaxCategoryLength = 100;
    public const int MaxNoteLength = 500;
    public const int MaxPlacement = 999;

    private static readonly string[] Statuses = [Registered, Withdrawn, Competed];

    /// <summary>
    /// A result (placement or note) only belongs to someone who competed, and nobody competed
    /// before the competition began.
    /// </summary>
    public static Dictionary<string, string[]> ValidateUpdate(
        string? status, string? category, int? placement, string? resultNote, DateOnly competitionStartsOn, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();

        if (status is null || !Statuses.Contains(status))
            errors["status"] = ["Status mora biti registered, withdrawn ili competed."];
        if (category is { Length: > MaxCategoryLength })
            errors["category"] = [$"Najviše {MaxCategoryLength} znakova."];
        if (placement is { } p && (p < 1 || p > MaxPlacement))
            errors["placement"] = [$"Plasman mora biti između 1 i {MaxPlacement}."];
        if (resultNote is { Length: > MaxNoteLength })
            errors["resultNote"] = [$"Najviše {MaxNoteLength} znakova."];

        if (status != Competed && (placement is not null || !string.IsNullOrWhiteSpace(resultNote)))
            errors["status"] = ["Rezultat se može upisati samo za člana koji je nastupio (competed)."];
        else if (status == Competed && competitionStartsOn > today)
            errors["status"] = ["Natjecanje još nije počelo."];

        return errors;
    }
}

public enum AttentionItem
{
    Membership,
    MedicalExam,
    Consent
}

public static class AttentionRules
{
    /// <summary>
    /// What a member's own screen should highlight: a membership or medical exam that is missing,
    /// running out or expired, and a missing consent. An active, healthy standing highlights nothing.
    /// </summary>
    public static IReadOnlyList<AttentionItem> For(
        MembershipStanding membership, MembershipStanding medical, bool consentPresent)
    {
        var items = new List<AttentionItem>();
        if (membership != MembershipStanding.Active) items.Add(AttentionItem.Membership);
        if (medical != MembershipStanding.Active) items.Add(AttentionItem.MedicalExam);
        if (!consentPresent) items.Add(AttentionItem.Consent);
        return items;
    }
}
