using System.Globalization;

namespace UfcX.Client;

public record ClubSettingsInfo(string Timezone, string Currency, int MedicalValidityMonths,
    int[] MembershipReminderDays, int[] MedicalReminderDays);

/// <summary>The currency is not part of it: the server does not change it.</summary>
public record ClubSettingsRequest(string? Timezone, int MedicalValidityMonths,
    int[]? MembershipReminderDays, int[]? MedicalReminderDays);

/// <summary>The club settings calls (admin only).</summary>
public static class StaffClubSettingsApi
{
    public static Task<ClubSettingsInfo> GetClubSettingsAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<ClubSettingsInfo>("api/club/settings", ct);

    public static Task<ClubSettingsInfo> SaveClubSettingsAsync(this ApiClient api, ClubSettingsRequest request, CancellationToken ct = default) =>
        api.PutAsync<ClubSettingsInfo>("api/club/settings", request, ct);
}

/// <summary>Texts and checks for the club settings screen (no UI, so they can be tested).</summary>
public static class ClubSettingsTexts
{
    public const int MaxTimezoneLength = 64;
    public const int MaxMedicalValidityMonths = 60;
    public const int MaxReminderDay = 365;
    public const int MaxReminders = 10;

    /// <summary>"7, 1" (largest first, the way the server keeps them).</summary>
    public static string DaysText(IEnumerable<int> days) => string.Join(", ", days.OrderByDescending(d => d));

    /// <summary>
    /// Reads "7, 1" (commas, semicolons or spaces between the numbers). Gives the days from the largest, without repeats.
    /// </summary>
    public static bool TryParseDays(string? text, out int[] days, out string? error)
    {
        days = [];
        var parts = (text ?? "").Split(new[] { ',', ';', ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) { error = "Upiši barem jedan broj dana, npr. 7, 1."; return false; }

        var parsed = new List<int>();
        foreach (var part in parts)
        {
            if (part.Length > 4 || !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var day))
            { error = "Dani moraju biti brojevi odvojeni zarezom, npr. 7, 1."; return false; }
            if (day > MaxReminderDay) { error = $"Svaki broj mora biti od 0 do {MaxReminderDay}."; return false; }
            parsed.Add(day);
        }

        var distinct = parsed.Distinct().OrderByDescending(d => d).ToArray();
        if (distinct.Length > MaxReminders) { error = $"Najviše {MaxReminders} brojeva."; return false; }

        days = distinct;
        error = null;
        return true;
    }

    /// <summary>Checks what was typed and builds the request. On a problem, error says what to fix.</summary>
    public static bool TryBuild(string? timezone, string? medicalMonths, string? membershipDays, string? medicalDays,
        out ClubSettingsRequest? request, out string? error)
    {
        request = null;

        var zone = timezone?.Trim() ?? "";
        if (zone.Length == 0 || zone.Length > MaxTimezoneLength)
        { error = "Upiši vremensku zonu, npr. Europe/Zagreb."; return false; }

        var monthsText = medicalMonths?.Trim() ?? "";
        if (monthsText.Length > 3 || !int.TryParse(monthsText, NumberStyles.None, CultureInfo.InvariantCulture, out var months)
            || months < 1 || months > MaxMedicalValidityMonths)
        { error = $"Valjanost liječničkog pregleda je broj mjeseci od 1 do {MaxMedicalValidityMonths}."; return false; }

        if (!TryParseDays(membershipDays, out var membership, out var membershipError))
        { error = "Podsjetnici za članarinu: " + membershipError; return false; }

        if (!TryParseDays(medicalDays, out var medical, out var medicalError))
        { error = "Podsjetnici za liječnički pregled: " + medicalError; return false; }

        error = null;
        request = new ClubSettingsRequest(zone, months, membership, medical);
        return true;
    }
}
