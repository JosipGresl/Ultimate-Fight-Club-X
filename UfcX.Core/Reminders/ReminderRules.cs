using System.Globalization;

namespace UfcX.Core.Reminders;

public enum ReminderKind { None, Expiring, Expired }

/// <summary>What the daily job should do for one thing that expires. DaysBefore is set only for Expiring.</summary>
public record ReminderDecision(ReminderKind Kind, int DaysBefore = 0);

public static class ReminderPlanner
{
    /// <summary>
    /// An expiry notice is sent for this many days after the end and no longer, so the very first run
    /// on old data does not flood people with notices about things that ended long ago.
    /// </summary>
    public const int ExpiredWindowDays = 7;

    /// <summary>
    /// Decides which reminder is due today for something that is valid until a date.
    /// Several "days before" values may be due at once (for example when the job did not run for a few
    /// days); only the most urgent one (the smallest) counts, so nobody gets two notices for one expiry.
    /// </summary>
    public static ReminderDecision Decide(DateOnly today, DateOnly validUntil, IEnumerable<int> reminderDays)
    {
        var daysLeft = validUntil.DayNumber - today.DayNumber;

        if (daysLeft < 0)
            return -daysLeft <= ExpiredWindowDays ? new ReminderDecision(ReminderKind.Expired) : new ReminderDecision(ReminderKind.None);

        var due = reminderDays.Where(d => d >= 0 && daysLeft <= d).OrderBy(d => d).ToList();
        return due.Count == 0 ? new ReminderDecision(ReminderKind.None) : new ReminderDecision(ReminderKind.Expiring, due[0]);
    }
}

public enum ReminderSubject { Membership, MedicalExam }

public static class ReminderTexts
{
    private static readonly CultureInfo Croatian = new("hr-HR");

    /// <summary>
    /// The text of a notice. It names the member and the date, nothing else: a medical exam
    /// notice must never say more than that an exam is running out.
    /// </summary>
    public static (string Title, string Body) Build(
        ReminderSubject subject, ReminderKind kind, string memberName, DateOnly validUntil, int daysLeft)
    {
        var date = validUntil.ToString("dd.MM.yyyy.", Croatian);
        var what = subject == ReminderSubject.Membership ? "Članarina" : "Liječnički pregled";

        if (kind == ReminderKind.Expired)
        {
            var verb = subject == ReminderSubject.Membership ? "istekla" : "istekao";   // the verb agrees with the noun
            return ($"{what} je {verb}", $"{what} za člana {memberName} {verb} je {date}");
        }

        var when = daysLeft switch
        {
            0 => "ističe danas",
            1 => "ističe sutra",
            _ => $"ističe za {daysLeft} dana"
        };
        return ($"{what} {when}", $"{what} za člana {memberName} vrijedi do {date}");
    }
}
