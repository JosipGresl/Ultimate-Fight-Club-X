namespace UfcX.Client;

// These records mirror what the API sends and receives. They are kept here, not shared with the server
// project, so the app never depends on ASP.NET. The API integration tests are what keeps the two in step.

public record LoginRequest(string Email, string Password, long? ClubId);

public record UserInfo(long Id, string Email, string DisplayName, long ClubId, IReadOnlyList<string> Roles);

public record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, UserInfo User, string? RefreshToken = null,
    bool MustChangePassword = false);

public record RefreshRequest(string RefreshToken);

public record LinkedMember(long MemberId, string FullName, string AccessAs);

public record MeResponse(long UserId, string Email, string DisplayName, long ClubId,
    IReadOnlyList<string> Roles, IReadOnlyList<LinkedMember> Members);

public record MeMembership(string Standing, DateOnly? PaidUntil, int? DaysLeft, decimal? AmountDue, string? Currency);

public record MeMedical(string Standing, DateOnly? ValidUntil, int? DaysLeft);

public record MeConsent(string RequiredKind, bool Present);

/// <summary>Attention lists what the screen should highlight: Membership, MedicalExam, Consent.</summary>
public record MeMember(long MemberId, string FullName, string AccessAs, IReadOnlyList<string> Groups,
    MeMembership Membership, MeMedical Medical, MeConsent Consent, IReadOnlyList<string> Attention);

public record OverviewResponse(long UserId, string DisplayName, IReadOnlyList<string> Roles,
    int UnreadNotifications, IReadOnlyList<MeMember> Members);

public record NotificationInfo(long Id, string Type, string Title, string Body, DateOnly? RelatedDate,
    long? MemberId, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);
