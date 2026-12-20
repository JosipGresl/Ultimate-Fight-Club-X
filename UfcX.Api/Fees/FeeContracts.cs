namespace UfcX.Api.Fees;

public record FeePlanSummary(long Id, string Name, int MinSports, int? MaxSports, decimal Amount, string Currency,
    int PeriodMonths, DateOnly ValidFrom, DateOnly? ValidUntil);

public record CreateFeePlanRequest(string Name, int MinSports, int? MaxSports, decimal Amount,
    DateOnly ValidFrom, DateOnly? ValidUntil, int? PeriodMonths);

/// <summary>The whole plan again (not a patch). PeriodMonths left out keeps the current length.</summary>
public record UpdateFeePlanRequest(string Name, int MinSports, int? MaxSports, decimal Amount,
    DateOnly ValidFrom, DateOnly? ValidUntil, int? PeriodMonths);

/// <summary>AmountDue and Currency are null for roles that must not see money (trainers).</summary>
public record PeriodInfo(long Id, DateOnly ValidFrom, DateOnly ValidUntil, string Status, int SportsCount,
    decimal? AmountDue, string? Currency);

public record MembershipStatus(long MemberId, string Standing, DateOnly? PaidUntil, int? DaysLeft, PeriodInfo? Pending);

/// <summary>One current member in the fees overview.</summary>
public record MembershipOverviewRow(long MemberId, string FullName, string Standing, DateOnly? PaidUntil, int? DaysLeft, PeriodInfo? Pending);
