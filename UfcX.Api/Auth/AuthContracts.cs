namespace UfcX.Api.Auth;

public record LoginRequest(string Email, string Password, long? ClubId);
public record UserInfo(long Id, string Email, string DisplayName, long ClubId, IReadOnlyList<string> Roles);
/// <summary>MustChangePassword: the token only opens the change of the password until that is done.</summary>
public record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, UserInfo User, string RefreshToken, bool MustChangePassword = false);
public record RefreshRequest(string? RefreshToken);

public record AcceptInvitationRequest(string Token, string Password, string DisplayName);
public record AcceptInvitationResponse(long UserId, string Email);

public record CreateInvitationRequest(string Email, string Role, long? MemberId);
/// <summary>
/// The token is returned once, here. Only its hash is stored. It is null (and NeedsApproval is true) when a trainer
/// made the invitation: the code is created when an admin approves it, and only the admin gets it.
/// </summary>
public record CreateInvitationResponse(long Id, string? Token, DateTimeOffset ExpiresAt, bool NeedsApproval = false, bool EmailSent = false);

public record LinkedMember(long MemberId, string FullName, string AccessAs);
public record MeResponse(long UserId, string Email, string DisplayName, long ClubId,
    IReadOnlyList<string> Roles, IReadOnlyList<LinkedMember> Members);
