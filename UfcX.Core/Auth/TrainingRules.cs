namespace UfcX.Core.Auth;

public static class AttendanceStatuses
{
    public const string Present = "present";
    public const string Absent = "absent";
    public const string Excused = "excused";

    public static bool IsValid(string? status) => status is Present or Absent or Excused;
}

public static class SessionRules
{
    public static readonly TimeSpan MaxLength = TimeSpan.FromHours(6);

    /// <summary>Returns an error message, or null when the session times are acceptable.</summary>
    public static string? Validate(DateTimeOffset startsAt, DateTimeOffset endsAt)
    {
        if (endsAt <= startsAt) return "Trening mora završiti nakon početka.";
        if (endsAt - startsAt > MaxLength) return "Trening ne može trajati dulje od 6 sati.";
        return null;
    }
}

public static class AttendanceRules
{
    /// <summary>Was the member in the group on that day? The joining and leaving days both count.</summary>
    public static bool WasInGroupOn(DateOnly joinedOn, DateOnly? leftOn, DateOnly day) =>
        joinedOn <= day && (leftOn is null || day <= leftOn);

    /// <summary>Admins and trainers record attendance (a trainer only in their own groups).</summary>
    public static bool CanRecord(IEnumerable<string> roles) =>
        roles.Contains(ClubRoles.Admin) || roles.Contains(ClubRoles.Trainer);

    /// <summary>Only admins create groups.</summary>
    public static bool CanCreateGroups(IEnumerable<string> roles) => roles.Contains(ClubRoles.Admin);
}
