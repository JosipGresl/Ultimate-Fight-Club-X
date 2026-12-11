namespace UfcX.Core.Auth;

/// <summary>Roles a person can have inside one club. Stored as text in club_user_roles.</summary>
public static class ClubRoles
{
    public const string Admin = "admin";
    public const string Trainer = "trainer";
    public const string Member = "member";
    public const string Guardian = "guardian";

    public static readonly IReadOnlyList<string> All = [Admin, Trainer, Member, Guardian];

    public static bool IsKnown(string? role) => role is not null && All.Contains(role);
}
