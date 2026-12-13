using UfcX.Core.Reminders;

namespace UfcX.Tests;

public class ReminderRulesTests
{
    private static readonly DateOnly Today = new(2026, 6, 10);
    private static readonly int[] Days = [7, 1];

    private static ReminderDecision Decide(int daysLeft, int[]? days = null) =>
        ReminderPlanner.Decide(Today, Today.AddDays(daysLeft), days ?? Days);

    [Theory]
    [InlineData(30)]
    [InlineData(8)]
    public void Nothing_is_sent_before_the_first_reminder_day(int daysLeft) =>
        Assert.Equal(ReminderKind.None, Decide(daysLeft).Kind);

    [Fact] public void The_first_reminder_goes_out_exactly_7_days_before()
    {
        var d = Decide(7);
        Assert.Equal(ReminderKind.Expiring, d.Kind);
        Assert.Equal(7, d.DaysBefore);
    }

    [Theory]
    [InlineData(6, 7)]
    [InlineData(2, 7)]
    public void Between_the_reminder_days_the_earlier_one_still_counts_if_it_was_missed(int daysLeft, int expected) =>
        Assert.Equal(expected, Decide(daysLeft).DaysBefore);

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void On_the_last_day_and_the_day_before_the_most_urgent_reminder_is_chosen(int daysLeft)
    {
        var d = Decide(daysLeft);
        Assert.Equal(ReminderKind.Expiring, d.Kind);
        Assert.Equal(1, d.DaysBefore);   // never both 7 and 1
    }

    [Fact] public void A_job_that_did_not_run_for_days_sends_only_one_notice()
    {
        // 1 day left: both "7" and "1" are due, but only "1" is returned
        Assert.Equal(1, Decide(1).DaysBefore);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-7)]
    public void A_recently_expired_item_gets_an_expired_notice(int daysLeft) =>
        Assert.Equal(ReminderKind.Expired, Decide(daysLeft).Kind);

    [Fact] public void An_item_that_expired_long_ago_gets_nothing() =>
        Assert.Equal(ReminderKind.None, Decide(-8).Kind);

    [Fact] public void No_reminder_days_means_no_expiring_notice() =>
        Assert.Equal(ReminderKind.None, Decide(3, []).Kind);

    [Fact] public void Medical_reminders_use_their_own_days()
    {
        int[] medical = [30, 7];
        Assert.Equal(ReminderKind.None, Decide(31, medical).Kind);
        Assert.Equal(30, Decide(30, medical).DaysBefore);
        Assert.Equal(7, Decide(5, medical).DaysBefore);
    }

    [Fact] public void Negative_reminder_days_are_ignored() =>
        Assert.Equal(ReminderKind.None, Decide(3, [-1]).Kind);

    // ----- texts
    [Fact] public void The_membership_text_names_the_member_the_date_and_when()
    {
        var (title, body) = ReminderTexts.Build(ReminderSubject.Membership, ReminderKind.Expiring, "Ana Horvat", new DateOnly(2026, 6, 17), 7);
        Assert.Equal("Članarina ističe za 7 dana", title);
        Assert.Equal("Članarina za člana Ana Horvat vrijedi do 17.06.2026.", body);
    }

    [Theory]
    [InlineData(0, "Članarina ističe danas")]
    [InlineData(1, "Članarina ističe sutra")]
    public void Today_and_tomorrow_have_their_own_wording(int daysLeft, string title) =>
        Assert.Equal(title, ReminderTexts.Build(ReminderSubject.Membership, ReminderKind.Expiring, "A", Today, daysLeft).Title);

    [Fact] public void An_expired_notice_says_it_has_expired_with_the_right_grammatical_gender()
    {
        var (membershipTitle, _) = ReminderTexts.Build(ReminderSubject.Membership, ReminderKind.Expired, "Ana Horvat", new DateOnly(2026, 6, 1), -3);
        var (examTitle, examBody) = ReminderTexts.Build(ReminderSubject.MedicalExam, ReminderKind.Expired, "Ana Horvat", new DateOnly(2026, 6, 1), -3);

        Assert.Equal("Članarina je istekla", membershipTitle);
        Assert.Equal("Liječnički pregled je istekao", examTitle);
        Assert.Equal("Liječnički pregled za člana Ana Horvat istekao je 01.06.2026.", examBody);
    }

    [Fact] public void A_medical_notice_never_says_more_than_that_the_exam_runs_out()
    {
        var (title, body) = ReminderTexts.Build(ReminderSubject.MedicalExam, ReminderKind.Expiring, "Ana Horvat", new DateOnly(2026, 6, 17), 7);
        Assert.Equal("Liječnički pregled ističe za 7 dana", title);
        Assert.Equal("Liječnički pregled za člana Ana Horvat vrijedi do 17.06.2026.", body);
    }
}
