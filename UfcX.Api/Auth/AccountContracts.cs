namespace UfcX.Api.Auth;

public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <summary>
/// One account of the club. CanManage is false for the admin's own account, for other admins and for accounts that
/// also belong to another club (changing those would reach into that club).
/// </summary>
public record AccountInfo(long Id, string Email, string DisplayName, IReadOnlyList<string> Roles,
    IReadOnlyList<string> Members, bool IsActive, bool IsSelf, bool CanManage);

/// <summary>Shown once, to the admin who asked. It is not stored anywhere in readable form.</summary>
public record PasswordResetResponse(string TemporaryPassword);

/// <summary>State is "awaiting_approval", "pending", "accepted" or "expired". The token itself is never listed (only its hash is stored).</summary>
public record InvitationInfo(long Id, string Email, string Role, long? MemberId, string? MemberName,
    string? InvitedBy, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? AcceptedAt, string State);
