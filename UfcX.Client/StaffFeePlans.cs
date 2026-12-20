using System.Globalization;

namespace UfcX.Client;

/// <summary>One price list entry: what the club charges for a number of sports during a period of time.</summary>
public record FeePlanSummary(long Id, string Name, int MinSports, int? MaxSports, decimal Amount, string Currency,
    int PeriodMonths, DateOnly ValidFrom, DateOnly? ValidUntil);

/// <summary>Used for a new plan and, whole again, for a changed one (the server does not take patches).</summary>
public record FeePlanRequest(string Name, int MinSports, int? MaxSports, decimal Amount,
    DateOnly ValidFrom, DateOnly? ValidUntil, int? PeriodMonths);

/// <summary>What was typed on the plan form, before it is checked.</summary>
public record FeePlanForm(string? Name, string? MinSports, string? MaxSports, string? Amount, string? PeriodMonths,
    DateOnly ValidFrom, DateOnly? ValidUntil);

/// <summary>The price list calls (admin only; the server refuses everyone else).</summary>
public static class StaffFeePlansApi
{
    /// <summary>Plans that are valid now or later; with includeEnded also the ones that ended.</summary>
    public static Task<List<FeePlanSummary>> GetFeePlansAsync(this ApiClient api, bool includeEnded = false, CancellationToken ct = default) =>
        api.GetAsync<List<FeePlanSummary>>($"api/fee-plans?includeEnded={(includeEnded ? "true" : "false")}", ct);

    public static Task<FeePlanSummary> CreateFeePlanAsync(this ApiClient api, FeePlanRequest request, CancellationToken ct = default) =>
        api.PostAsync<FeePlanSummary>("api/fee-plans", request, ct);

    public static Task<FeePlanSummary> UpdateFeePlanAsync(this ApiClient api, long planId, FeePlanRequest request, CancellationToken ct = default) =>
        api.PutAsync<FeePlanSummary>($"api/fee-plans/{planId}", request, ct);
}

/// <summary>Texts and checks for the price list screen (no UI, so they can be tested).</summary>
public static class FeePlanTexts
{
    public const int MaxNameLength = 120;
    public const int MaxSports = 100;
    public const decimal MaxAmount = 10_000m;
    public const int MaxPeriodMonths = 24;

    private static bool IsDigits(string text, int minLength, int maxLength) =>
        text.Length >= minLength && text.Length <= maxLength && text.All(c => c is >= '0' and <= '9');

    /// <summary>"50", "50,5", "50.00" are fine; a sign, spaces inside, thousands separators or a third decimal are not.</summary>
    public static bool TryParseAmount(string? text, out decimal amount)
    {
        amount = 0;
        var typed = (text?.Trim() ?? "").Replace(',', '.');
        var parts = typed.Split('.');
        if (parts.Length > 2 || !IsDigits(parts[0], 1, 5)) return false;
        if (parts.Length == 2 && !IsDigits(parts[1], 1, 2)) return false;
        return decimal.TryParse(typed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    private static bool TryParseWhole(string? text, out int value)
    {
        value = 0;
        var typed = text?.Trim() ?? "";
        return typed.Length is > 0 and <= 4 && int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Checks the form and builds the request. On a problem, error says what to fix.</summary>
    public static bool TryBuild(FeePlanForm form, out FeePlanRequest? request, out string? error)
    {
        request = null;

        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0 || name.Length > MaxNameLength) { error = $"Naziv je obavezan (najviše {MaxNameLength} znakova)."; return false; }

        if (!TryParseWhole(form.MinSports, out var min) || min < 1 || min > MaxSports)
        { error = $"Najmanje sportova: broj od 1 do {MaxSports}."; return false; }

        int? max = null;
        if (!string.IsNullOrWhiteSpace(form.MaxSports))
        {
            if (!TryParseWhole(form.MaxSports, out var parsedMax) || parsedMax > MaxSports)
            { error = $"Najviše sportova: broj do {MaxSports} ili ostavi prazno za \"bez ograničenja\"."; return false; }
            if (parsedMax < min) { error = "Najviše sportova ne može biti manje od najmanje."; return false; }
            max = parsedMax;
        }

        if (!TryParseAmount(form.Amount, out var amount))
        { error = "Upiši iznos brojkama, npr. 50 ili 50,00 (najviše dvije decimale)."; return false; }
        if (amount <= 0 || amount > MaxAmount) { error = "Iznos mora biti veći od 0 i najviše 10000."; return false; }

        if (!TryParseWhole(form.PeriodMonths, out var months) || months < 1 || months > MaxPeriodMonths)
        { error = $"Trajanje je broj mjeseci od 1 do {MaxPeriodMonths}."; return false; }

        if (form.ValidUntil is { } until && until < form.ValidFrom)
        { error = "Kraj ne može biti prije početka."; return false; }

        error = null;
        request = new FeePlanRequest(name, min, max, amount, form.ValidFrom, form.ValidUntil, months);
        return true;
    }

    /// <summary>"sport", "sporta", "sportova" the way Croatian counts: 1, 2-4, 5+, and 11-14 take the plural.</summary>
    public static string SportWord(int count) => (count % 100, count % 10) switch
    {
        (>= 11 and <= 14, _) => "sportova",
        (_, 1) => "sport",
        (_, >= 2 and <= 4) => "sporta",
        _ => "sportova"
    };

    public static string MonthWord(int count) => (count % 100, count % 10) switch
    {
        (>= 11 and <= 14, _) => "mjeseci",
        (_, 1) => "mjesec",
        (_, >= 2 and <= 4) => "mjeseca",
        _ => "mjeseci"
    };

    /// <summary>"1 sport", "2 sporta", "1–3 sportova", "2 ili više sportova".</summary>
    public static string SportsText(int min, int? max) => max switch
    {
        null => $"{min} ili više sportova",
        { } m when m == min => $"{min} {SportWord(min)}",
        { } m => $"{min}–{m} sportova"
    };

    public static string PeriodText(int months) => $"{months} {MonthWord(months)}";

    /// <summary>"50,00 EUR za 1 mjesec"</summary>
    public static string Price(FeePlanSummary plan) =>
        $"{ProfileTexts.Money(plan.Amount, plan.Currency)} za {PeriodText(plan.PeriodMonths)}";

    public static bool IsEnded(FeePlanSummary plan, DateOnly today) => plan.ValidUntil is { } until && until < today;

    public static string ValidityText(FeePlanSummary plan, DateOnly today)
    {
        if (plan.ValidUntil is { } until && until < today) return $"Završio {ProfileTexts.Date(until)}";
        if (plan.ValidFrom > today)
            return plan.ValidUntil is { } end
                ? $"Počinje {ProfileTexts.Date(plan.ValidFrom)}, do {ProfileTexts.Date(end)}"
                : $"Počinje {ProfileTexts.Date(plan.ValidFrom)}";
        return plan.ValidUntil is { } last
            ? $"Vrijedi od {ProfileTexts.Date(plan.ValidFrom)} do {ProfileTexts.Date(last)}"
            : $"Vrijedi od {ProfileTexts.Date(plan.ValidFrom)}";
    }

    /// <summary>Plans in force first, by number of sports; plans that ended come last.</summary>
    public static List<FeePlanSummary> Sort(IEnumerable<FeePlanSummary> plans, DateOnly today) =>
        plans.OrderBy(p => IsEnded(p, today))
            .ThenBy(p => p.MinSports)
            .ThenBy(p => p.ValidFrom)
            .ThenBy(p => p.Id)
            .ToList();
}
