using System.Net.Mail;

namespace UfcX.Client;

public record InviteRequest(string Email, string Role, long? MemberId);

/// <summary>
/// The token is returned only once, here; the server keeps just its hash. A trainer gets no token: an admin has to
/// approve the invitation first (NeedsApproval), and the admin gets the code.
/// </summary>
public record InvitationCreated(long Id, string? Token, DateTimeOffset ExpiresAt, bool NeedsApproval = false, bool EmailSent = false);

public record AcceptInviteRequest(string Token, string Password, string DisplayName);

public record AcceptedInvitation(long UserId, string Email);

/// <summary>The calls for inviting a member or a guardian into the app, and for accepting such an invitation.</summary>
public static class InvitationsApi
{
    /// <summary>Staff creates an invitation for the member's own account or for a guardian (role "member" or "guardian").</summary>
    public static Task<InvitationCreated> InviteAsync(this ApiClient api, string email, string role, long memberId,
        CancellationToken ct = default) =>
        api.PostAsync<InvitationCreated>("api/invitations", new InviteRequest(email.Trim(), role, memberId), ct);

    /// <summary>An admin approves an invitation a trainer asked for and gets the code to send to the person.</summary>
    public static Task<InvitationCreated> ApproveInvitationAsync(this ApiClient api, long invitationId, CancellationToken ct = default) =>
        api.PostAsync<InvitationCreated>($"api/invitations/{invitationId}/approve", null, ct);

    /// <summary>An admin invites a new trainer. A trainer belongs to the club, not to one member, so there is no member.</summary>
    public static Task<InvitationCreated> InviteTrainerAsync(this ApiClient api, string email, CancellationToken ct = default) =>
        api.PostAsync<InvitationCreated>("api/invitations", new InviteRequest(email.Trim(), InvitationTexts.TrainerRole, null), ct);

    /// <summary>Makes the account. Nobody is signed in yet, so no token is sent.</summary>
    public static Task<AcceptedInvitation> AcceptInvitationAsync(this ApiClient api, string token, string password,
        string displayName, CancellationToken ct = default) =>
        api.PostAnonymousAsync<AcceptedInvitation>("api/auth/accept-invitation",
            new AcceptInviteRequest(InvitationTexts.NormalizeToken(token), password, displayName.Trim()), ct);
}

/// <summary>Texts and small rules for the invitation screens (no UI, so they can be tested).</summary>
public static class InvitationTexts
{
    public const string MemberRole = "member";
    public const string GuardianRole = "guardian";
    public const string TrainerRole = "trainer";

    public const int AdultAge = 18;
    public const int PasswordMinLength = 10;
    public const int PasswordMaxLength = 128;

    public static string RoleLabel(string role) => role switch
    {
        MemberRole => "Član",
        GuardianRole => "Skrbnik (roditelj)",
        TrainerRole => "Trener",
        _ => role
    };

    /// <summary>
    /// Who can be invited for a member of this age: always the member, and a guardian only for a minor.
    /// When the age is not known, only the member (the server decides in the end).
    /// </summary>
    public static IReadOnlyList<string> RolesFor(int? age) =>
        age is < AdultAge ? [MemberRole, GuardianRole] : [MemberRole];

    /// <summary>The same check the server makes, so a typing mistake is caught before the call.</summary>
    public static string? ValidateEmail(string? email)
    {
        var typed = email?.Trim();
        if (string.IsNullOrEmpty(typed)) return "Upiši e-poštu.";
        if (!MailAddress.TryCreate(typed, out var address) || address.Address != typed) return "Neispravna e-pošta.";
        return null;
    }

    public static string? ValidatePassword(string? password, string? repeat)
    {
        if (string.IsNullOrEmpty(password) || password.Length < PasswordMinLength)
            return $"Lozinka mora imati najmanje {PasswordMinLength} znakova.";
        if (password.Length > PasswordMaxLength)
            return $"Lozinka smije imati najviše {PasswordMaxLength} znakova.";
        if (password != repeat) return "Lozinke se ne podudaraju.";
        return null;
    }

    /// <summary>The first problem on the "I have an invitation" form, or null when it can be sent.</summary>
    public static string? ValidateAccept(string? token, string? displayName, string? password, string? repeat)
    {
        if (string.IsNullOrEmpty(NormalizeToken(token))) return "Upiši kod pozivnice.";
        if (string.IsNullOrWhiteSpace(displayName)) return "Upiši ime i prezime.";
        return ValidatePassword(password, repeat);
    }

    /// <summary>
    /// A code that was copied out of a message often carries spaces, line breaks or quotes around it.
    /// The code itself only has letters, digits, '-' and '_'.
    /// </summary>
    public static string NormalizeToken(string? token) =>
        token is null ? "" : new string(token.Where(c => !char.IsWhiteSpace(c) && c is not ('"' or '\'' or '<' or '>')).ToArray());

    public static string ExpiresText(DateTimeOffset expiresAt, TimeZoneInfo zone) =>
        ProfileTexts.Date(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(expiresAt, zone).DateTime));

    /// <summary>What a trainer reads after asking for an invitation.</summary>
    public static string WaitsForApproval(string email) =>
        $"Zahtjev za {email.Trim()} je poslan. Administrator ga mora odobriti (Više → Pozivnice) i on osobi šalje kod.";

    /// <summary>What the person receives: where to get the app, the server's address and the code.</summary>
    /// <param name="serverAddress">Left out of the message when empty: the app already knows its server.</param>
    public static string ShareMessage(string serverAddress, string token, DateTimeOffset expiresAt, TimeZoneInfo zone) =>
        "Pozivnica za aplikaciju Ultimate Fight Club X.\n\n" +
        "1. Instaliraj aplikaciju i na prijavi odaberi \"Imam pozivnicu\". Ako si već prijavljen, prvo se odjavi.\n" +
        (serverAddress.Length == 0
            ? $"2. Kod pozivnice: {token}\n\n"
            : $"2. Adresa poslužitelja: {serverAddress}\n3. Kod pozivnice: {token}\n\n") +
        $"Kod vrijedi do {ExpiresText(expiresAt, zone)} i može se upotrijebiti samo jednom. Nemoj ga dijeliti s drugima.";
}
