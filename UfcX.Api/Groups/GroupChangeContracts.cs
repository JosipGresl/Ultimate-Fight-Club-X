namespace UfcX.Api.Groups;

/// <summary>Both fields are required: a missing IsActive must not silently switch a sport or group off.</summary>
public record UpdateSportRequest(string? Name, bool? IsActive);

public record UpdateGroupRequest(string? Name, bool? IsActive);

public record UpdateSessionRequest(DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);
