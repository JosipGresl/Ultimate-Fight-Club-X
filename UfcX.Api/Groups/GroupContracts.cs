namespace UfcX.Api.Groups;

public record GroupSummary(long Id, string Name, long SportId, string SportName, bool IsActive);
public record CreateGroupRequest(long SportId, string Name);

public record SessionSummary(long Id, long GroupId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, long? TrainerUserId);
public record CreateSessionRequest(DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>Status is null while nothing has been recorded for that member yet.</summary>
public record AttendanceRow(long MemberId, string FullName, string? Status);
public record AttendanceEntry(long MemberId, string Status);
public record RecordAttendanceRequest(List<AttendanceEntry> Entries);

public record MemberAttendanceItem(long SessionId, long GroupId, DateTimeOffset StartsAt, string Status);
