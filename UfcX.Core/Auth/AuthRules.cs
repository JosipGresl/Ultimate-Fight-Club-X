namespace UfcX.Core.Auth;

/// <summary>Who may invite which role. Admin: everyone. Trainer: members and guardians only.</summary>
public static class InvitePolicy
{
    public static bool CanInvite(string inviterRole, string invitedRole) => inviterRole switch
    {
        ClubRoles.Admin => ClubRoles.IsKnown(invitedRole),
        ClubRoles.Trainer => invitedRole is ClubRoles.Member or ClubRoles.Guardian,
        _ => false
    };
}

public enum InvitationState { Usable, Used, Expired }

public static class InvitationRules
{
    /// <summary>An invitation is expired from the moment of its expiry (inclusive).</summary>
    public static InvitationState Check(DateTimeOffset now, DateTimeOffset expiresAt, DateTimeOffset? usedAt)
    {
        if (usedAt is not null) return InvitationState.Used;
        if (now >= expiresAt) return InvitationState.Expired;
        return InvitationState.Usable;
    }
}

public static class AgeRules
{
    public const int AdultAge = 18;

    public static bool IsMinor(DateOnly dateOfBirth, DateOnly today)
    {
        var age = today.Year - dateOfBirth.Year;
        if (dateOfBirth > today.AddYears(-age)) age--;
        return age < AdultAge;
    }
}

public enum ClubSelectionOutcome { Chosen, NoClub, MustChoose, NotAllowed }

public static class ClubSelection
{
    /// <summary>Picks the club a token is issued for. One club: automatic. Several: the client must say which.</summary>
    public static (ClubSelectionOutcome Outcome, long? ClubId) Choose(IReadOnlyCollection<long> clubIds, long? requested)
    {
        if (clubIds.Count == 0) return (ClubSelectionOutcome.NoClub, null);
        if (requested is { } r)
            return clubIds.Contains(r) ? (ClubSelectionOutcome.Chosen, r) : (ClubSelectionOutcome.NotAllowed, null);
        return clubIds.Count == 1
            ? (ClubSelectionOutcome.Chosen, clubIds.First())
            : (ClubSelectionOutcome.MustChoose, null);
    }
}

public static class PasswordRules
{
    public const int MinLength = 10;
    public const int MaxLength = 128;

    /// <summary>Returns an error message, or null when the password is acceptable.</summary>
    public static string? Validate(string? password, string? email = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return $"Lozinka mora imati najmanje {MinLength} znakova.";
        if (password.Length > MaxLength)
            return $"Lozinka smije imati najviše {MaxLength} znakova.";
        if (WeakPasswords.IsWeak(password, email))
            return "Ova lozinka je prečesta ili prelako pogodiva. Najbolje su tri-četiri nepovezane riječi.";
        return null;
    }
}
