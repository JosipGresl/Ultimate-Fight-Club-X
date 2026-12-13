namespace UfcX.Api.Me;

public record MeMembership(string Standing, DateOnly? PaidUntil, int? DaysLeft, decimal? AmountDue, string? Currency);

public record MeMedical(string Standing, DateOnly? ValidUntil, int? DaysLeft);

public record MeConsent(string RequiredKind, bool Present);

/// <summary>Attention lists what the screen should highlight: Membership, MedicalExam, Consent.</summary>
public record MeMember(
    long MemberId, string FullName, string AccessAs, IReadOnlyList<string> Groups,
    MeMembership Membership, MeMedical Medical, MeConsent Consent, IReadOnlyList<string> Attention);

public record OverviewResponse(
    long UserId, string DisplayName, IReadOnlyList<string> Roles, int UnreadNotifications, IReadOnlyList<MeMember> Members);
