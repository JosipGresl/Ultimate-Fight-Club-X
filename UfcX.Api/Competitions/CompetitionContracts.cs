namespace UfcX.Api.Competitions;

public record CompetitionInfo(
    long Id, string Name, string? Location, DateOnly StartsOn, DateOnly? EndsOn, DateOnly? RegistrationDeadline,
    string? Description, string? ExternalUrl, long? SportId, bool IsPublished, string Phase);

public record SaveCompetitionRequest(
    string? Name, string? Location, DateOnly StartsOn, DateOnly? EndsOn, DateOnly? RegistrationDeadline,
    string? Description, string? ExternalUrl, long? SportId);

public record EntryInfo(long MemberId, string MemberName, string Status, string? Category, short? Placement, string? ResultNote);

public record AddEntryRequest(long MemberId, string? Category);

/// <summary>A full replacement of the entry's status and result.</summary>
public record UpdateEntryRequest(string? Status, string? Category, int? Placement, string? ResultNote);

/// <summary>One line of a member's competition history.</summary>
public record MemberCompetitionInfo(
    long CompetitionId, string Name, DateOnly StartsOn, string Status, string? Category, short? Placement, string? ResultNote);
