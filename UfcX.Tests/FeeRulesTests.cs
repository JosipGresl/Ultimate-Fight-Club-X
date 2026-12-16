using UfcX.Core.Fees;

namespace UfcX.Tests;

public class FeeRulesTests
{
    private static readonly DateOnly Jan1 = new(2026, 1, 1);

    private static readonly FeePlanInfo One = new(1, 1, 1, 50m, "EUR", 1, Jan1, null);
    private static readonly FeePlanInfo Several = new(2, 2, null, 60m, "EUR", 1, Jan1, null);

    // ----- counting sports
    [Fact] public void Two_groups_of_the_same_sport_count_as_one_sport() =>
        Assert.Equal(1, FeePlanSelector.CountDistinctSports([7, 7]));

    [Fact] public void Different_sports_are_counted_separately() =>
        Assert.Equal(3, FeePlanSelector.CountDistinctSports([1, 2, 3, 2]));

    [Fact] public void No_groups_means_no_sports() =>
        Assert.Equal(0, FeePlanSelector.CountDistinctSports([]));

    // ----- picking the plan
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(5, 2)]
    public void The_right_plan_is_chosen_by_sports_count(int sports, long expectedPlanId) =>
        Assert.Equal(expectedPlanId, FeePlanSelector.Select([One, Several], sports, Jan1)!.Id);

    [Fact] public void Zero_sports_match_no_plan() =>
        Assert.Null(FeePlanSelector.Select([One, Several], 0, Jan1));

    [Fact] public void A_plan_is_not_used_before_it_starts() =>
        Assert.Null(FeePlanSelector.Select([One], 1, Jan1.AddDays(-1)));

    [Fact] public void A_plan_is_used_on_its_last_day_but_not_after()
    {
        var ending = One with { ValidUntil = new DateOnly(2026, 6, 30) };
        Assert.NotNull(FeePlanSelector.Select([ending], 1, new DateOnly(2026, 6, 30)));
        Assert.Null(FeePlanSelector.Select([ending], 1, new DateOnly(2026, 7, 1)));
    }

    [Fact] public void A_price_change_applies_from_the_day_it_starts()
    {
        var old = One with { Id = 1, Amount = 50m, ValidUntil = new DateOnly(2026, 8, 31) };
        var next = One with { Id = 3, Amount = 55m, ValidFrom = new DateOnly(2026, 9, 1) };

        Assert.Equal(50m, FeePlanSelector.Select([old, next], 1, new DateOnly(2026, 8, 31))!.Amount);
        Assert.Equal(55m, FeePlanSelector.Select([old, next], 1, new DateOnly(2026, 9, 1))!.Amount);
    }

    // ----- period dates
    [Fact] public void A_first_period_starts_today_and_ends_the_day_before_the_same_date_next_month()
    {
        var (from, until) = PeriodRules.Next(new DateOnly(2026, 3, 10), null, 1);
        Assert.Equal(new DateOnly(2026, 3, 10), from);
        Assert.Equal(new DateOnly(2026, 4, 9), until);
    }

    [Fact] public void Renewing_before_expiry_continues_without_a_gap()
    {
        var (from, until) = PeriodRules.Next(new DateOnly(2026, 3, 5), new DateOnly(2026, 3, 9), 1);
        Assert.Equal(new DateOnly(2026, 3, 10), from);
        Assert.Equal(new DateOnly(2026, 4, 9), until);
    }

    [Fact] public void Renewing_the_day_after_expiry_still_has_no_gap()
    {
        var (from, _) = PeriodRules.Next(new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 9), 1);
        Assert.Equal(new DateOnly(2026, 3, 10), from);
    }

    [Fact] public void Renewing_long_after_expiry_starts_today()
    {
        var (from, _) = PeriodRules.Next(new DateOnly(2026, 6, 1), new DateOnly(2026, 3, 9), 1);
        Assert.Equal(new DateOnly(2026, 6, 1), from);
    }

    [Fact] public void A_period_starting_on_the_31st_ends_at_the_end_of_the_shorter_month()
    {
        var (_, until) = PeriodRules.Next(new DateOnly(2026, 1, 31), null, 1);
        Assert.Equal(new DateOnly(2026, 2, 27), until);   // 28 Feb minus a day: documented behaviour
    }

    [Fact] public void Longer_periods_work_too()
    {
        var (_, until) = PeriodRules.Next(new DateOnly(2026, 1, 1), null, 3);
        Assert.Equal(new DateOnly(2026, 3, 31), until);
    }

    // ----- standing
    [Theory]
    [InlineData("2026-03-20", MembershipStanding.Active)]
    [InlineData("2026-03-18", MembershipStanding.ExpiringSoon)]   // 7 days left
    [InlineData("2026-03-11", MembershipStanding.ExpiringSoon)]   // today is the last day
    [InlineData("2026-03-10", MembershipStanding.Expired)]
    public void Standing_depends_on_the_paid_until_date(string paidUntil, MembershipStanding expected) =>
        Assert.Equal(expected, PeriodRules.Standing(new DateOnly(2026, 3, 11), DateOnly.Parse(paidUntil)));

    [Fact] public void Never_paid_is_its_own_standing() =>
        Assert.Equal(MembershipStanding.None, PeriodRules.Standing(Jan1, null));

    [Fact] public void Days_left_counts_down_and_goes_negative()
    {
        Assert.Equal(5, PeriodRules.DaysLeft(new DateOnly(2026, 3, 5), new DateOnly(2026, 3, 10)));
        Assert.Equal(0, PeriodRules.DaysLeft(new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 10)));
        Assert.Equal(-2, PeriodRules.DaysLeft(new DateOnly(2026, 3, 12), new DateOnly(2026, 3, 10)));
        Assert.Null(PeriodRules.DaysLeft(Jan1, null));
    }

    // ----- access
    [Theory]
    [InlineData("admin", true, true)]
    [InlineData("trainer", false, false)]
    [InlineData("member", false, true)]
    [InlineData("guardian", false, true)]
    public void Only_admin_manages_and_trainers_do_not_see_amounts(string role, bool manages, bool seesAmounts)
    {
        Assert.Equal(manages, FeeAccess.CanManage([role]));
        Assert.Equal(seesAmounts, FeeAccess.CanSeeAmounts([role]));
    }

    [Theory]
    [InlineData("admin", true)]
    [InlineData("trainer", true)]
    [InlineData("member", false)]
    [InlineData("guardian", false)]
    public void Only_admins_and_trainers_see_the_overview(string role, bool expected) =>
        Assert.Equal(expected, FeeAccess.CanSeeOverview([role]));
}
