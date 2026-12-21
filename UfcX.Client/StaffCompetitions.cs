using System.Globalization;

namespace UfcX.Client;

/// <summary>Used for a new competition and, whole again, for a changed one (the server does not take patches).</summary>
public record CompetitionRequest(
    string Name, string? Location, DateOnly StartsOn, DateOnly? EndsOn, DateOnly? RegistrationDeadline,
    string? Description, string? ExternalUrl, long? SportId);

/// <summary>What was typed on the competition form, before it is checked.</summary>
public record CompetitionForm(
    string? Name, string? Location, DateOnly StartsOn, DateOnly? EndsOn, DateOnly? RegistrationDeadline,
    string? Description, string? ExternalUrl, long? SportId);

/// <summary>One member of the club on a competition's list.</summary>
public record CompetitionEntryInfo(
    long MemberId, string MemberName, string Status, string? Category, short? Placement, string? ResultNote);

public record AddCompetitionEntryRequest(long MemberId, string? Category);

/// <summary>A full replacement of the entry's status and result.</summary>
public record UpdateCompetitionEntryRequest(string Status, string? Category, int? Placement, string? ResultNote);

/// <summary>What was typed on the entry form, before it is checked.</summary>
public record CompetitionEntryForm(string? Status, string? Category, string? Placement, string? ResultNote);

/// <summary>The competition calls of the staff screens (admin and trainers; the server refuses everyone else).</summary>
public static class StaffCompetitionsApi
{
    /// <summary>Upcoming and running competitions, published or not; with includePast also the finished ones.</summary>
    public static Task<List<CompetitionInfo>> ListCompetitionsAsync(this ApiClient api, bool includePast = false, CancellationToken ct = default) =>
        api.GetAsync<List<CompetitionInfo>>($"api/competitions?includePast={(includePast ? "true" : "false")}", ct);

    public static Task<CompetitionInfo> GetCompetitionAsync(this ApiClient api, long id, CancellationToken ct = default) =>
        api.GetAsync<CompetitionInfo>($"api/competitions/{id}", ct);

    public static Task<CompetitionInfo> CreateCompetitionAsync(this ApiClient api, CompetitionRequest request, CancellationToken ct = default) =>
        api.PostAsync<CompetitionInfo>("api/competitions", request, ct);

    public static Task<CompetitionInfo> UpdateCompetitionAsync(this ApiClient api, long id, CompetitionRequest request, CancellationToken ct = default) =>
        api.PutAsync<CompetitionInfo>($"api/competitions/{id}", request, ct);

    /// <summary>Makes the competition visible to members and notifies them. A second call changes nothing.</summary>
    public static Task<CompetitionInfo> PublishCompetitionAsync(this ApiClient api, long id, CancellationToken ct = default) =>
        api.PostAsync<CompetitionInfo>($"api/competitions/{id}/publish", null, ct);

    public static Task<List<CompetitionEntryInfo>> GetCompetitionEntriesAsync(this ApiClient api, long id, CancellationToken ct = default) =>
        api.GetAsync<List<CompetitionEntryInfo>>($"api/competitions/{id}/entries", ct);

    public static Task<CompetitionEntryInfo> AddCompetitionEntryAsync(this ApiClient api, long id, long memberId, string? category = null, CancellationToken ct = default) =>
        api.PostAsync<CompetitionEntryInfo>($"api/competitions/{id}/entries", new AddCompetitionEntryRequest(memberId, category), ct);

    public static Task<CompetitionEntryInfo> UpdateCompetitionEntryAsync(this ApiClient api, long id, long memberId, UpdateCompetitionEntryRequest request, CancellationToken ct = default) =>
        api.PutAsync<CompetitionEntryInfo>($"api/competitions/{id}/entries/{memberId}", request, ct);
}

/// <summary>Texts and checks for the competition screens (no UI, so they can be tested).</summary>
public static class CompetitionTexts
{
    public const int MaxNameLength = 200;
    public const int MaxLocationLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const int MaxCategoryLength = 100;
    public const int MaxNoteLength = 500;
    public const int MaxPlacement = 999;

    public const string Registered = "registered";
    public const string Withdrawn = "withdrawn";
    public const string Competed = "competed";

    /// <summary>The statuses an entry can have, in the order the screen offers them.</summary>
    public static readonly IReadOnlyList<string> Statuses = [Registered, Withdrawn, Competed];

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Checks the form the way the server does and builds the request. On a problem, error says what to fix.</summary>
    public static bool TryBuild(CompetitionForm form, out CompetitionRequest? request, out string? error)
    {
        request = null;

        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0 || name.Length > MaxNameLength)
        { error = $"Naziv je obavezan (najviše {MaxNameLength} znakova)."; return false; }

        var location = Clean(form.Location);
        if (location is { Length: > MaxLocationLength })
        { error = $"Mjesto: najviše {MaxLocationLength} znakova."; return false; }

        if (form.EndsOn is { } end && end < form.StartsOn)
        { error = "Kraj ne može biti prije početka."; return false; }

        if (form.RegistrationDeadline is { } deadline && deadline > form.StartsOn)
        { error = "Rok prijave ne može biti nakon početka."; return false; }

        var link = Clean(form.ExternalUrl);
        if (link is not null && !SafeLink.TryGet(link, out _))
        { error = "Poveznica mora biti puna https adresa (najviše 500 znakova)."; return false; }

        var description = Clean(form.Description);
        if (description is { Length: > MaxDescriptionLength })
        { error = $"Opis: najviše {MaxDescriptionLength} znakova."; return false; }

        error = null;
        request = new CompetitionRequest(name, location, form.StartsOn, form.EndsOn, form.RegistrationDeadline,
            description, link, form.SportId);
        return true;
    }

    /// <summary>Running and upcoming ones first, soonest first; finished ones last, the latest first.</summary>
    public static List<CompetitionInfo> Sort(IEnumerable<CompetitionInfo> competitions) =>
        competitions
            .OrderBy(c => c.Phase == "Finished")
            .ThenBy(c => c.Phase == "Finished" ? -c.StartsOn.DayNumber : c.StartsOn.DayNumber)
            .ThenBy(c => c.Id)
            .ToList();

    public static string? SportName(long? sportId, IEnumerable<SportInfo> sports) =>
        sportId is { } id ? sports.FirstOrDefault(s => s.Id == id)?.Name : null;

    /// <summary>"20.03.2027. · Zagreb · Judo", the parts that exist.</summary>
    public static string Subtitle(CompetitionInfo c, string? sportName)
    {
        var parts = new List<string> { ProfileTexts.DateRange(c.StartsOn, c.EndsOn) };
        if (!string.IsNullOrWhiteSpace(c.Location)) parts.Add(c.Location.Trim());
        if (!string.IsNullOrWhiteSpace(sportName)) parts.Add(sportName.Trim());
        return string.Join(" · ", parts);
    }

    public static string PublishText(bool isPublished) =>
        isPublished ? "Objavljeno: članovi ga vide." : "Nije objavljeno: vidi ga samo osoblje.";

    public static string DeadlineText(CompetitionInfo c) =>
        c.RegistrationDeadline is { } d ? $"Rok prijave: {ProfileTexts.Date(d)}" : "";

    /// <summary>The question before publishing. Publishing cannot be taken back, so the text says so.</summary>
    public static string PublishConfirm(CompetitionInfo c, string? sportName) =>
        string.IsNullOrWhiteSpace(sportName)
            ? $"Objaviti natjecanje \"{c.Name}\"? Obavijest će dobiti svi aktivni članovi koji imaju račun. Objava se ne može povući."
            : $"Objaviti natjecanje \"{c.Name}\"? Obavijest će dobiti članovi sporta {sportName.Trim()} koji imaju račun. Objava se ne može povući.";

    public static string StatusLabel(string status) => ProfileTexts.EntryStatus(status);

    /// <summary>"Nastupio/la · -80 kg · 2. mjesto", or just the status when there is no result.</summary>
    public static string EntryLine(CompetitionEntryInfo e)
    {
        var result = ProfileTexts.Result(e.Category, e.Placement, e.ResultNote);
        var status = StatusLabel(e.Status);
        return result.Length == 0 ? status : $"{status} · {result}";
    }

    /// <summary>A result can only be written once the competition has begun.</summary>
    public static bool CanRecordResult(DateOnly startsOn, DateOnly today) => startsOn <= today;

    /// <summary>Members who can still be entered: still in the club and not on the list yet, by name.</summary>
    public static List<MemberSummary> AvailableMembers(IEnumerable<MemberSummary> all, IEnumerable<CompetitionEntryInfo> entries)
    {
        var entered = entries.Select(e => e.MemberId).ToHashSet();
        return all.Where(m => m.LeftOn is null && !entered.Contains(m.Id))
            .OrderBy(m => m.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(m => m.Id)
            .ToList();
    }

    private static bool TryParsePlacement(string? text, out int value)
    {
        value = 0;
        var typed = text?.Trim() ?? "";
        return typed.Length is > 0 and <= 3 && typed.All(c => c is >= '0' and <= '9')
            && int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Checks the entry form like the server does: a result (place or note) only belongs to someone who
    /// competed, and nobody competed before the competition began.
    /// </summary>
    public static bool TryBuildEntry(
        CompetitionEntryForm form, DateOnly startsOn, DateOnly today, out UpdateCompetitionEntryRequest? request, out string? error)
    {
        request = null;

        var status = form.Status;
        if (status is null || !Statuses.Contains(status))
        { error = "Odaberi status."; return false; }

        var category = Clean(form.Category);
        if (category is { Length: > MaxCategoryLength })
        { error = $"Kategorija: najviše {MaxCategoryLength} znakova."; return false; }

        var note = Clean(form.ResultNote);
        if (note is { Length: > MaxNoteLength })
        { error = $"Bilješka: najviše {MaxNoteLength} znakova."; return false; }

        int? placement = null;
        if (!string.IsNullOrWhiteSpace(form.Placement))
        {
            if (!TryParsePlacement(form.Placement, out var parsed) || parsed < 1 || parsed > MaxPlacement)
            { error = $"Plasman je broj od 1 do {MaxPlacement}."; return false; }
            placement = parsed;
        }

        if (status != Competed && (placement is not null || note is not null))
        { error = "Rezultat se može upisati samo za člana koji je nastupio."; return false; }
        if (status == Competed && !CanRecordResult(startsOn, today))
        { error = "Natjecanje još nije počelo."; return false; }

        error = null;
        request = new UpdateCompetitionEntryRequest(status, category, placement, note);
        return true;
    }
}
