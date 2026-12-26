namespace UfcX.Api.Members;

public record MemberSummary(long Id, string FullName, DateOnly? DateOfBirth, DateOnly JoinedOn,
    DateOnly? LeftOn, string? MembershipCategory);

/// <summary>Oib is filled in only for an admin; everyone else gets null.</summary>
public record MemberDetail(long Id, string FullName, DateOnly? DateOfBirth, DateOnly JoinedOn,
    DateOnly? LeftOn, string? MembershipCategory, string? Oib, bool IsAnonymized = false);

public record SaveMemberRequest(string FullName, DateOnly DateOfBirth, string? Oib,
    DateOnly? JoinedOn, string? MembershipCategory);

public record LeaveRequest(DateOnly? LeftOn);
