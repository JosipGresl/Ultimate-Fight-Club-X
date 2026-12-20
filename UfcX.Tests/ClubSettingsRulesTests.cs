using UfcX.Core.Clubs;

namespace UfcX.Tests;

public class ClubSettingsRulesTests
{
    private static CleanSettings Ok(string tz = "Europe/Zagreb", int months = 12, int[]? membership = null, int[]? medical = null)
    {
        Assert.True(ClubSettingsRules.TryClean(tz, months, membership ?? [7, 1], medical ?? [30, 7], out var clean, out var problem));
        Assert.Null(problem);
        return clean!;
    }

    private static SettingsProblem Bad(string? tz = "Europe/Zagreb", int months = 12, int[]? membership = null, int[]? medical = null, bool nullMembership = false)
    {
        Assert.False(ClubSettingsRules.TryClean(tz, months, nullMembership ? null : membership ?? [7, 1], medical ?? [30, 7], out var clean, out var problem));
        Assert.Null(clean);
        return problem!;
    }

    [Fact]
    public void Good_values_are_accepted_and_the_days_come_sorted_from_the_largest_without_repeats()
    {
        var clean = Ok(membership: [1, 7, 7, 3], medical: [7, 30]);

        Assert.Equal("Europe/Zagreb", clean.Timezone);
        Assert.Equal(12, clean.MedicalValidityMonths);
        Assert.Equal(new short[] { 7, 3, 1 }, clean.MembershipReminderDays);
        Assert.Equal(new short[] { 30, 7 }, clean.MedicalReminderDays);
    }

    [Fact]
    public void The_timezone_is_trimmed_and_must_exist()
    {
        Assert.Equal("Europe/Zagreb", Ok(tz: "  Europe/Zagreb ").Timezone);
        Assert.Equal("timezone", Bad(tz: "Mars/Olympus").Field);
        Assert.Equal("timezone", Bad(tz: "").Field);
        Assert.Equal("timezone", Bad(tz: "   ").Field);
        Assert.Equal("timezone", Bad(tz: null).Field);
        Assert.Equal("timezone", Bad(tz: new string('a', 65)).Field);
    }

    [Fact]
    public void The_medical_validity_is_between_1_and_60_months()
    {
        Assert.Equal(1, Ok(months: 1).MedicalValidityMonths);
        Assert.Equal(60, Ok(months: 60).MedicalValidityMonths);
        Assert.Equal("medicalValidityMonths", Bad(months: 0).Field);
        Assert.Equal("medicalValidityMonths", Bad(months: -1).Field);
        Assert.Equal("medicalValidityMonths", Bad(months: 61).Field);
    }

    [Fact]
    public void Reminder_days_need_one_to_ten_numbers_between_0_and_365()
    {
        Assert.Equal(new short[] { 0 }, Ok(membership: [0]).MembershipReminderDays);
        Assert.Equal(new short[] { 365 }, Ok(medical: [365]).MedicalReminderDays);
        Assert.Equal(10, Ok(membership: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]).MembershipReminderDays.Length);

        Assert.Equal("membershipReminderDays", Bad(membership: []).Field);
        Assert.Equal("membershipReminderDays", Bad(nullMembership: true).Field);
        Assert.Equal("membershipReminderDays", Bad(membership: [-1]).Field);
        Assert.Equal("membershipReminderDays", Bad(membership: [366]).Field);
        Assert.Equal("membershipReminderDays", Bad(membership: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]).Field);
        Assert.Equal("medicalReminderDays", Bad(medical: []).Field);
        Assert.Equal("medicalReminderDays", Bad(medical: [5, -3]).Field);
        Assert.Equal("medicalReminderDays", Bad(medical: [400]).Field);
    }

    [Fact]
    public void Repeats_do_not_count_towards_the_limit_of_ten()
    {
        Assert.Equal(new short[] { 7 }, Ok(membership: [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7]).MembershipReminderDays);
    }
}
