namespace UfcX.Client;

/// <summary>AmountDue and Currency are null for roles that must not see money (trainers).</summary>
public record PeriodInfo(long Id, DateOnly ValidFrom, DateOnly ValidUntil, string Status, int SportsCount,
    decimal? AmountDue, string? Currency);

public record MembershipStatus(long MemberId, string Standing, DateOnly? PaidUntil, int? DaysLeft, PeriodInfo? Pending);

/// <summary>One line of the fees overview: a current member and where their membership stands.</summary>
public record MembershipRow(long MemberId, string FullName, string Standing, DateOnly? PaidUntil, int? DaysLeft, PeriodInfo? Pending);

/// <summary>The calls the fees screens make, as typed methods on top of ApiClient.</summary>
public static class StaffFeesApi
{
    /// <summary>All current members the account may see, with their standing (one call, not one per member).</summary>
    public static Task<List<MembershipRow>> GetMembershipsAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<List<MembershipRow>>("api/memberships", ct);

    public static Task<MembershipStatus> GetMembershipAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.GetAsync<MembershipStatus>($"api/members/{memberId}/membership", ct);

    /// <summary>Issues the next period at the price that fits the member's sports (admin only).</summary>
    public static Task<PeriodInfo> CreatePeriodAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.PostAsync<PeriodInfo>($"api/members/{memberId}/membership-periods", null, ct);

    /// <summary>Records that the pending period was paid in cash (admin only).</summary>
    public static Task<PeriodInfo> PayCashAsync(this ApiClient api, long periodId, CancellationToken ct = default) =>
        api.PostAsync<PeriodInfo>($"api/membership-periods/{periodId}/cash-payment", null, ct);
}

/// <summary>Texts and small rules for the fees screens (no UI, so they can be tested).</summary>
public static class FeeTexts
{
    public const string None = "None";
    public const string Active = "Active";
    public const string ExpiringSoon = "ExpiringSoon";
    public const string Expired = "Expired";

    private static int Order(string standing) => standing switch
    {
        Expired => 0,
        None => 1,
        ExpiringSoon => 2,
        Active => 3,
        _ => 4
    };

    public static bool IsProblem(string standing) => standing is Expired or None;

    public static Display Standing(string standing, DateOnly? paidUntil, int? daysLeft) => standing switch
    {
        None => new("Nema evidentirane uplate", Tone.Bad),
        Expired when paidUntil is { } until => new($"Kasni (vrijedilo do {ProfileTexts.Date(until)})", Tone.Bad),
        ExpiringSoon when paidUntil is { } until =>
            new($"Dospijeva {ProfileTexts.Date(until)}" + (daysLeft is { } d and >= 0 ? $" (još {ProfileTexts.Days(d)})" : ""), Tone.Warning),
        Active when paidUntil is { } until => new($"Plaćeno do {ProfileTexts.Date(until)}", Tone.Good),
        _ => new("Nepoznato stanje", Tone.Neutral)
    };

    public static Display Row(MembershipRow row) => Standing(row.Standing, row.PaidUntil, row.DaysLeft);

    /// <summary>"Čeka uplatu: 50,00 EUR za 01.12.2026. – 31.12.2026." (a trainer sees no amount).</summary>
    public static string PendingText(PeriodInfo? pending)
    {
        if (pending is null) return "";
        var period = ProfileTexts.DateRange(pending.ValidFrom, pending.ValidUntil);
        return pending.AmountDue is { } amount
            ? $"Čeka uplatu: {ProfileTexts.Money(amount, pending.Currency)} za {period}"
            : $"Čeka uplatu za {period}";
    }

    /// <summary>Those who are late first, then without a payment, then those about to run out; by name inside a group.</summary>
    public static List<MembershipRow> Filter(IEnumerable<MembershipRow> rows, bool onlyProblems) =>
        rows.Where(r => !onlyProblems || IsProblem(r.Standing))
            .OrderBy(r => Order(r.Standing))
            .ThenBy(r => r.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static string Summary(IEnumerable<MembershipRow> rows)
    {
        var list = rows.ToList();
        return $"Kasne: {list.Count(r => r.Standing == Expired)} · Bez uplate: {list.Count(r => r.Standing == None)} · " +
               $"Dospijevaju uskoro: {list.Count(r => r.Standing == ExpiringSoon)}";
    }

    public static string CashConfirm(string memberName, PeriodInfo period) =>
        period.AmountDue is { } amount
            ? $"Evidentirati gotovinsku uplatu od {ProfileTexts.Money(amount, period.Currency)} za {memberName} " +
              $"({ProfileTexts.DateRange(period.ValidFrom, period.ValidUntil)})?"
            : $"Evidentirati gotovinsku uplatu za {memberName}?";
}
