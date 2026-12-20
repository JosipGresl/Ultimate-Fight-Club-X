namespace UfcX.Api.Clubs;

public record ClubSettingsInfo(string Timezone, string Currency, int MedicalValidityMonths,
    int[] MembershipReminderDays, int[] MedicalReminderDays);

/// <summary>The currency is not part of it on purpose (see the endpoint).</summary>
public record ClubSettingsRequest(string? Timezone, int MedicalValidityMonths,
    int[]? MembershipReminderDays, int[]? MedicalReminderDays);
