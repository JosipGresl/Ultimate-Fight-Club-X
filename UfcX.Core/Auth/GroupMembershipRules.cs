namespace UfcX.Core.Auth;

/// <summary>Who manages sports, group members and trainers, and what a valid date or name looks like.</summary>
public static class GroupMembershipRules
{
    public const int MaxSportNameLength = 100;

    /// <summary>Only admins create sports, put members into groups or take them out, and assign trainers.</summary>
    public static bool CanManage(IEnumerable<string> roles) => roles.Contains(ClubRoles.Admin);

    /// <summary>Admins and trainers may look at sports and at the members of groups they run.</summary>
    public static bool CanView(IEnumerable<string> roles) =>
        roles.Contains(ClubRoles.Admin) || roles.Contains(ClubRoles.Trainer);

    public static string? ValidateSportName(string? name) =>
        string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxSportNameLength
            ? $"Naziv je obavezan (najviše {MaxSportNameLength} znakova)."
            : null;

    /// <summary>The day a member joins a group cannot be in the future.</summary>
    public static string? ValidateJoin(DateOnly joinedOn, DateOnly today) =>
        joinedOn > today ? "Datum pristupa ne može biti u budućnosti." : null;

    /// <summary>The day a member leaves a group: not before they joined, not in the future.</summary>
    public static string? ValidateLeave(DateOnly joinedOn, DateOnly leftOn, DateOnly today)
    {
        if (leftOn < joinedOn) return "Datum izlaska ne može biti prije datuma pristupa.";
        if (leftOn > today) return "Datum izlaska ne može biti u budućnosti.";
        return null;
    }
}
