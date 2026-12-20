namespace UfcX.Core.Clubs;

/// <summary>What is wrong with a club setting: which field and what to tell the person.</summary>
public record SettingsProblem(string Field, string Message);

/// <summary>The club settings after they were checked and tidied up (days sorted from the largest, no duplicates).</summary>
public record CleanSettings(string Timezone, int MedicalValidityMonths, short[] MembershipReminderDays, short[] MedicalReminderDays);

/// <summary>The rules for editing the club settings. No database types, so they can be tested alone.</summary>
public static class ClubSettingsRules
{
    public const int MaxTimezoneLength = 64;      // the size of the column
    public const int MaxMedicalValidityMonths = 60;
    public const int MaxReminderDay = 365;
    public const int MaxReminders = 10;

    /// <summary>
    /// Checks the new values. At least one reminder day is required for each kind: the reminders and the
    /// fee overview take the largest of them, and an empty list has no largest.
    /// </summary>
    public static bool TryClean(
        string? timezone, int medicalValidityMonths,
        IEnumerable<int>? membershipReminderDays, IEnumerable<int>? medicalReminderDays,
        out CleanSettings? clean, out SettingsProblem? problem)
    {
        clean = null;

        var zone = timezone?.Trim() ?? "";
        if (!IsKnownTimezone(zone))
        {
            problem = new("timezone", "Nepoznata vremenska zona. Upiši naziv poput Europe/Zagreb.");
            return false;
        }

        if (medicalValidityMonths < 1 || medicalValidityMonths > MaxMedicalValidityMonths)
        {
            problem = new("medicalValidityMonths", $"Valjanost liječničkog pregleda mora biti od 1 do {MaxMedicalValidityMonths} mjeseci.");
            return false;
        }

        var membership = CleanDays(membershipReminderDays);
        if (membership is null)
        {
            problem = new("membershipReminderDays", DaysMessage);
            return false;
        }

        var medical = CleanDays(medicalReminderDays);
        if (medical is null)
        {
            problem = new("medicalReminderDays", DaysMessage);
            return false;
        }

        problem = null;
        clean = new CleanSettings(zone, medicalValidityMonths, membership, medical);
        return true;
    }

    public static readonly string DaysMessage =
        $"Upiši od 1 do {MaxReminders} brojeva dana (od 0 do {MaxReminderDay}), npr. 7, 1.";

    public static bool IsKnownTimezone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaxTimezoneLength) return false;
        try { TimeZoneInfo.FindSystemTimeZoneById(id); return true; }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>The days from the largest to the smallest without repeats, or null when they are not acceptable.</summary>
    public static short[]? CleanDays(IEnumerable<int>? days)
    {
        if (days is null) return null;
        var list = days.Distinct().ToList();
        if (list.Count is 0 or > MaxReminders) return null;
        if (list.Any(d => d < 0 || d > MaxReminderDay)) return null;
        return list.OrderByDescending(d => d).Select(d => (short)d).ToArray();
    }
}
