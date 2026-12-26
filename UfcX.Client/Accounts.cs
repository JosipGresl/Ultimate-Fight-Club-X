namespace UfcX.Client;

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public record AccountInfo(long Id, string Email, string DisplayName, IReadOnlyList<string> Roles,
    IReadOnlyList<string> Members, bool IsActive, bool IsSelf, bool CanManage);

public record PasswordResetResponse(string TemporaryPassword);

public record InvitationInfo(long Id, string Email, string Role, long? MemberId, string? MemberName,
    string? InvitedBy, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? AcceptedAt, string State);

/// <summary>Passwords, the club's accounts and the invitations that were sent.</summary>
public static class AccountsApi
{
    /// <summary>Anyone who is signed in changes their own password. A wrong current password comes back as a 400 on "currentPassword".</summary>
    public static Task ChangePasswordAsync(this ApiClient api, string currentPassword, string newPassword, CancellationToken ct = default) =>
        api.PostAsync("api/me/password", new ChangePasswordRequest(currentPassword, newPassword), ct);

    /// <summary>The accounts of the club (admin only).</summary>
    public static Task<List<AccountInfo>> GetAccountsAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<List<AccountInfo>>("api/users", ct);

    /// <summary>A new temporary password for the account. The server shows it only now.</summary>
    public static Task<PasswordResetResponse> ResetPasswordAsync(this ApiClient api, long userId, CancellationToken ct = default) =>
        api.PostAsync<PasswordResetResponse>($"api/users/{userId}/reset-password", null, ct);

    public static Task DeactivateAccountAsync(this ApiClient api, long userId, CancellationToken ct = default) =>
        api.PostAsync($"api/users/{userId}/deactivate", null, ct);

    public static Task ActivateAccountAsync(this ApiClient api, long userId, CancellationToken ct = default) =>
        api.PostAsync($"api/users/{userId}/activate", null, ct);

    /// <summary>Waiting invitations (all of them with includeClosed). An admin gets the whole club's, a trainer their own.</summary>
    public static Task<List<InvitationInfo>> GetInvitationsAsync(this ApiClient api, bool includeClosed = false, CancellationToken ct = default) =>
        api.GetAsync<List<InvitationInfo>>($"api/invitations?includeClosed={(includeClosed ? "true" : "false")}", ct);

    public static Task RevokeInvitationAsync(this ApiClient api, long invitationId, CancellationToken ct = default) =>
        api.DeleteAsync($"api/invitations/{invitationId}", ct);
}

/// <summary>Texts and small rules for the password and account screens (no UI, so they can be tested).</summary>
public static class AccountTexts
{
    public const string ActionReset = "Nova lozinka";
    public const string ActionDeactivate = "Deaktiviraj račun";
    public const string ActionActivate = "Aktiviraj račun";

    public const string StateAwaitingApproval = "awaiting_approval";
    public const string StatePending = "pending";
    public const string StateAccepted = "accepted";
    public const string StateExpired = "expired";

    public static string RoleLabel(string role) => role switch
    {
        "admin" => "Administrator",
        "trainer" => "Trener",
        "member" => "Član",
        "guardian" => "Skrbnik (roditelj)",
        _ => role
    };

    public static string RolesText(IEnumerable<string> roles) => string.Join(", ", roles.Select(RoleLabel));

    /// <summary>The first problem on the "change password" form, or null when it can be sent.</summary>
    public static string? ValidateChange(string? current, string? next, string? repeat)
    {
        if (string.IsNullOrEmpty(current)) return "Upiši trenutnu lozinku.";
        var problem = InvitationTexts.ValidatePassword(next, repeat);
        if (problem is not null) return problem;
        if (next == current) return "Nova lozinka mora biti drugačija od trenutne.";
        return null;
    }

    /// <summary>"Ana Horvat" or, when the account has no name, its e-mail.</summary>
    public static string Title(AccountInfo account) =>
        string.IsNullOrWhiteSpace(account.DisplayName) ? account.Email : account.DisplayName;

    /// <summary>"Trener · ana@klub.hr" and, for an account of a member, "Član: Ana Horvat".</summary>
    public static string Subtitle(AccountInfo account)
    {
        var text = $"{RolesText(account.Roles)} · {account.Email}";
        if (account.Members.Count > 0) text += $" · {string.Join(", ", account.Members)}";
        return text;
    }

    public static string StatusText(AccountInfo account) =>
        account.IsSelf ? "Tvoj račun" : account.IsActive ? "Aktivan" : "Deaktiviran";

    public static Tone StatusTone(AccountInfo account) =>
        account.IsSelf ? Tone.Neutral : account.IsActive ? Tone.Good : Tone.Bad;

    /// <summary>What an admin may do with the account. Nothing for his own account, other admins and accounts of another club.</summary>
    public static IReadOnlyList<string> Actions(AccountInfo account)
    {
        if (!account.CanManage) return [];
        return [ActionReset, account.IsActive ? ActionDeactivate : ActionActivate];
    }

    public static string ResetConfirm(AccountInfo account) =>
        $"Napraviti novu lozinku za {Title(account)}? Stara lozinka prestaje vrijediti.";

    public static string DeactivateConfirm(AccountInfo account) =>
        $"Deaktivirati račun {Title(account)}? Osoba se odmah odjavljuje i ne može se prijaviti dok ga ne aktiviraš.";

    public static string ResetResult(AccountInfo account, string temporaryPassword) =>
        $"Nova lozinka za {Title(account)}:\n\n{temporaryPassword}\n\nPredaj je osobi i reci joj da je odmah promijeni " +
        "(Promijeni lozinku). Prikazuje se samo sada.";

    public static string AccountsSummary(IReadOnlyCollection<AccountInfo> accounts) =>
        accounts.Count == 0 ? "Nema računa." : $"Računa: {accounts.Count} · deaktiviranih: {accounts.Count(a => !a.IsActive)}";

    // ----- invitations -----

    public static string InvitationTitle(InvitationInfo invitation) => $"{invitation.Email} · {RoleLabel(invitation.Role)}";

    /// <summary>"Za člana: Ana Horvat · poslao: Marko" (parts that are not known are left out).</summary>
    public static string InvitationDetails(InvitationInfo invitation)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(invitation.MemberName)) parts.Add($"Za člana: {invitation.MemberName}");
        if (!string.IsNullOrWhiteSpace(invitation.InvitedBy)) parts.Add($"poslao: {invitation.InvitedBy}");
        return string.Join(" · ", parts);
    }

    public static string InvitationState(InvitationInfo invitation, TimeZoneInfo zone) => invitation.State switch
    {
        StateAwaitingApproval => "Čeka odobrenje administratora",
        StatePending => $"Čeka prihvaćanje, vrijedi do {InvitationTexts.ExpiresText(invitation.ExpiresAt, zone)}",
        StateAccepted => "Prihvaćena",
        StateExpired => $"Istekla {InvitationTexts.ExpiresText(invitation.ExpiresAt, zone)}",
        _ => invitation.State
    };

    public static Tone InvitationTone(InvitationInfo invitation) => invitation.State switch
    {
        StateAwaitingApproval => Tone.Bad,
        StatePending => Tone.Warning,
        StateAccepted => Tone.Good,
        _ => Tone.Neutral
    };

    /// <summary>An invitation that was used cannot be taken back; a waiting or an expired one can.</summary>
    public static bool CanRevoke(InvitationInfo invitation) => invitation.State != StateAccepted;

    /// <summary>Only an admin approves, and only what is still waiting for it.</summary>
    public static bool CanApprove(bool isAdmin, InvitationInfo invitation) => isAdmin && invitation.State == StateAwaitingApproval;

    /// <summary>The admin must check the address: whoever owns it will see the member's data and scans.</summary>
    public static string ApproveConfirm(InvitationInfo invitation) =>
        $"{invitation.InvitedBy ?? "Trener"} traži pristup:\n\n{invitation.Email}\n{RoleLabel(invitation.Role)}" +
        (string.IsNullOrWhiteSpace(invitation.MemberName) ? "" : $" za člana {invitation.MemberName}") +
        "\n\nTa osoba će vidjeti podatke i liječničke skenove člana. Provjeri s članom ili roditeljem da je adresa njihova.";

    public static string RevokeConfirm(InvitationInfo invitation) =>
        $"Povući pozivnicu za {invitation.Email}? Kôd koji je poslan više neće raditi.";
}
