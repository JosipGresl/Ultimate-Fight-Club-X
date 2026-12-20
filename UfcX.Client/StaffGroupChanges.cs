namespace UfcX.Client;

public record UpdateSportRequest(string Name, bool IsActive);
public record UpdateGroupRequest(string Name, bool IsActive);
public record UpdateSessionRequest(DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>Changing sports, groups and trainings that already exist.</summary>
public static class StaffGroupChangesApi
{
    /// <summary>Renames a sport or switches it off or on (admin). A sport with active groups cannot be switched off.</summary>
    public static Task<SportInfo> UpdateSportAsync(this ApiClient api, long sportId, string name, bool isActive, CancellationToken ct = default) =>
        api.PutAsync<SportInfo>($"api/sports/{sportId}", new UpdateSportRequest(name, isActive), ct);

    /// <summary>Renames a group or switches it off or on (admin). The sport of a group does not change.</summary>
    public static Task<GroupSummary> UpdateGroupAsync(this ApiClient api, long groupId, string name, bool isActive, CancellationToken ct = default) =>
        api.PutAsync<GroupSummary>($"api/groups/{groupId}", new UpdateGroupRequest(name, isActive), ct);

    /// <summary>Moves a training. Times are sent as UTC, like when it is created.</summary>
    public static Task<SessionSummary> UpdateSessionAsync(this ApiClient api, long sessionId,
        DateTimeOffset startsAt, DateTimeOffset endsAt, CancellationToken ct = default) =>
        api.PutAsync<SessionSummary>($"api/sessions/{sessionId}", new UpdateSessionRequest(startsAt.ToUniversalTime(), endsAt.ToUniversalTime()), ct);

    /// <summary>Cancels a training nobody was marked at (the server refuses when attendance was recorded).</summary>
    public static Task CancelSessionAsync(this ApiClient api, long sessionId, CancellationToken ct = default) =>
        api.DeleteAsync($"api/sessions/{sessionId}", ct);
}

/// <summary>Texts and small rules for editing sports, groups and trainings (no UI, so they can be tested).</summary>
public static class GroupChangeTexts
{
    public const string ActionRename = "Preimenuj";
    public const string ActionDeactivate = "Deaktiviraj";
    public const string ActionActivate = "Aktiviraj";

    /// <summary>"Boks" or "Boks · neaktivan".</summary>
    public static string SportLine(SportInfo sport) => sport.IsActive ? sport.Name : $"{sport.Name} · neaktivan";

    /// <summary>Active sports first, then by name.</summary>
    public static List<SportInfo> SortSports(IEnumerable<SportInfo> sports) =>
        sports.OrderByDescending(s => s.IsActive).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>What can be done with a sport or a group: rename it, and switch it off or on.</summary>
    public static string[] Actions(bool isActive) => [ActionRename, isActive ? ActionDeactivate : ActionActivate];

    public static string DeactivateGroupConfirm(string groupName) =>
        $"Deaktivirati grupu {groupName}? Za nju se više ne mogu stvarati treninzi ni dodavati članovi. " +
        "Članovi i dosadašnji dolasci ostaju.";

    public static string DeactivateSportConfirm(string sportName) =>
        $"Deaktivirati sport {sportName}? Nove grupe se za njega više ne mogu stvarati.";

    public static string ToggleGroupText(bool isActive) => isActive ? "Deaktiviraj grupu" : "Aktiviraj grupu";

    public static string CancelSessionConfirm(string sessionText) =>
        $"Otkazati trening {sessionText}? Briše se iz rasporeda. To je moguće samo dok nisu evidentirani dolasci.";

    /// <summary>The length of a training in whole minutes, to fill the form when it is edited.</summary>
    public static int Minutes(SessionSummary session) => (int)Math.Round((session.EndsAt - session.StartsAt).TotalMinutes);

    /// <summary>The day and the start time of a training in the given zone, to fill the form when it is edited.</summary>
    public static (DateTime Day, TimeSpan Time) LocalStart(SessionSummary session, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(session.StartsAt, zone);
        return (local.Date, local.TimeOfDay);
    }
}
