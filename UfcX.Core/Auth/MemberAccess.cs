namespace UfcX.Core.Auth;

/// <summary>Which members a person can see through the API.</summary>
public enum MemberScope
{
    /// <summary>No access.</summary>
    None,
    /// <summary>Only the members this account is linked to (a member themself, or a guardian's children).</summary>
    LinkedOnly,
    /// <summary>Only members of the groups the trainer is assigned to.</summary>
    TrainedGroups,
    /// <summary>Every member of the club.</summary>
    AllInClub
}

/// <summary>
/// Who may see and change members. A person can have several roles in a club; the widest
/// access wins. These rules are kept free of the database so they can be tested on their own.
/// </summary>
public static class MemberAccess
{
    public static MemberScope ScopeFor(IEnumerable<string> roles)
    {
        var scope = MemberScope.None;
        foreach (var role in roles)
        {
            var s = role switch
            {
                ClubRoles.Admin => MemberScope.AllInClub,
                ClubRoles.Trainer => MemberScope.TrainedGroups,
                ClubRoles.Member or ClubRoles.Guardian => MemberScope.LinkedOnly,
                _ => MemberScope.None
            };
            if (s > scope) scope = s;
        }
        return scope;
    }

    /// <summary>Only an admin sees the OIB.</summary>
    public static bool CanSeeOib(IEnumerable<string> roles) => roles.Contains(ClubRoles.Admin);

    /// <summary>Only an admin creates, changes or ends memberships.</summary>
    public static bool CanManage(IEnumerable<string> roles) => roles.Contains(ClubRoles.Admin);
}
