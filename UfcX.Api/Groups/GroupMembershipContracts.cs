namespace UfcX.Api.Groups;

public record SportInfo(long Id, string Name, bool IsActive);
public record CreateSportRequest(string? Name);

/// <summary>A member of a group. JoinedOn is the day they joined this group.</summary>
public record GroupMemberInfo(long MemberId, string FullName, DateOnly JoinedOn, DateOnly? LeftOn);
public record JoinGroupRequest(long MemberId, DateOnly? JoinedOn);
public record LeaveGroupRequest(DateOnly? LeftOn);

/// <summary>One line of a member's group history.</summary>
public record MemberGroupInfo(long GroupId, string GroupName, string SportName, DateOnly JoinedOn, DateOnly? LeftOn);

public record TrainerInfo(long UserId, string DisplayName, string Email);
