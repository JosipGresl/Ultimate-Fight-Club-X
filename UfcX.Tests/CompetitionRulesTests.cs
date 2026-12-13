using UfcX.Core.Auth;
using UfcX.Core.Competitions;
using UfcX.Core.Fees;

namespace UfcX.Tests;

public class CompetitionRulesTests
{
    private static readonly DateOnly Today = new(2026, 6, 10);

    // ----- access
    [Theory]
    [InlineData("admin", true)]
    [InlineData("trainer", true)]
    [InlineData("member", false)]
    [InlineData("guardian", false)]
    public void Only_admin_and_trainer_manage_competitions(string role, bool expected) =>
        Assert.Equal(expected, CompetitionAccess.CanManage([role]));

    [Fact] public void A_person_with_no_roles_manages_nothing() => Assert.False(CompetitionAccess.CanManage([]));

    [Fact] public void A_parent_who_is_also_a_trainer_manages_competitions() =>
        Assert.True(CompetitionAccess.CanManage(["guardian", "trainer"]));

    // ----- phase
    [Fact] public void Before_the_deadline_registration_is_open() =>
        Assert.Equal(CompetitionPhase.RegistrationOpen, CompetitionRules.Phase(Today, Today.AddDays(20), null, Today.AddDays(10)));

    [Fact] public void On_the_deadline_day_registration_is_still_open() =>
        Assert.Equal(CompetitionPhase.RegistrationOpen, CompetitionRules.Phase(Today, Today.AddDays(20), null, Today));

    [Fact] public void The_day_after_the_deadline_registration_is_closed() =>
        Assert.Equal(CompetitionPhase.RegistrationClosed, CompetitionRules.Phase(Today, Today.AddDays(20), null, Today.AddDays(-1)));

    [Fact] public void Without_a_deadline_registration_stays_open_until_the_start() =>
        Assert.Equal(CompetitionPhase.RegistrationOpen, CompetitionRules.Phase(Today, Today.AddDays(1), null, null));

    [Fact] public void On_the_first_day_the_competition_is_in_progress() =>
        Assert.Equal(CompetitionPhase.InProgress, CompetitionRules.Phase(Today, Today, null, null));

    [Fact] public void A_two_day_competition_is_in_progress_on_its_last_day() =>
        Assert.Equal(CompetitionPhase.InProgress, CompetitionRules.Phase(Today, Today.AddDays(-1), Today, null));

    [Fact] public void The_day_after_the_last_day_it_is_finished() =>
        Assert.Equal(CompetitionPhase.Finished, CompetitionRules.Phase(Today, Today.AddDays(-2), Today.AddDays(-1), null));

    [Fact] public void A_one_day_competition_yesterday_is_finished() =>
        Assert.Equal(CompetitionPhase.Finished, CompetitionRules.Phase(Today, Today.AddDays(-1), null, null));

    // ----- validation of a competition
    private static Dictionary<string, string[]> Validate(
        string? name = "Državno prvenstvo", int startsIn = 30, int? endsIn = null, int? deadlineIn = 20, string? url = "https://smoothcomp.com/en/event/1") =>
        CompetitionRules.Validate(name, Today.AddDays(startsIn), endsIn is { } e ? Today.AddDays(e) : null,
            deadlineIn is { } d ? Today.AddDays(d) : null, url);

    [Fact] public void A_normal_competition_is_valid() => Assert.Equal(0, Validate().Count);

    [Fact] public void Only_the_name_and_the_start_are_required() =>
        Assert.Equal(0, Validate(endsIn: null, deadlineIn: null, url: null).Count);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void The_name_is_required(string? name) => Assert.True(Validate(name).ContainsKey("name"));

    [Fact] public void A_name_of_200_characters_is_fine_and_201_is_not()
    {
        Assert.False(Validate(new string('a', 200)).ContainsKey("name"));
        Assert.True(Validate(new string('a', 201)).ContainsKey("name"));
    }

    [Fact] public void The_end_may_not_be_before_the_start() => Assert.True(Validate(startsIn: 30, endsIn: 29).ContainsKey("endsOn"));
    [Fact] public void The_end_may_be_the_start_day() => Assert.False(Validate(startsIn: 30, endsIn: 30).ContainsKey("endsOn"));
    [Fact] public void The_deadline_may_not_be_after_the_start() => Assert.True(Validate(startsIn: 30, deadlineIn: 31).ContainsKey("registrationDeadline"));
    [Fact] public void The_deadline_may_be_the_start_day() => Assert.False(Validate(startsIn: 30, deadlineIn: 30).ContainsKey("registrationDeadline"));

    [Theory]
    [InlineData("https://smoothcomp.com/en/event/1", true)]
    [InlineData("http://smoothcomp.com/en/event/1", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("ftp://smoothcomp.com/x", false)]
    [InlineData("smoothcomp.com/en/event/1", false)]
    [InlineData("https://user:pass@smoothcomp.com/x", false)]
    [InlineData("https://", false)]
    [InlineData("not a url", false)]
    public void Only_a_plain_https_link_is_accepted(string url, bool expected) =>
        Assert.Equal(expected, CompetitionRules.IsSafeUrl(url));

    [Fact] public void A_link_longer_than_500_characters_is_refused() =>
        Assert.False(CompetitionRules.IsSafeUrl("https://smoothcomp.com/" + new string('a', 500)));

    [Fact] public void An_unsafe_link_is_reported_on_the_link_field() => Assert.True(Validate(url: "javascript:alert(1)").ContainsKey("externalUrl"));
    [Fact] public void Several_mistakes_are_all_reported() => Assert.Equal(3, Validate(name: "", startsIn: 30, endsIn: 20, deadlineIn: 40, url: null).Count);

    // ----- entries
    private static Dictionary<string, string[]> Update(
        string? status, int? placement = null, string? note = null, string? category = null, int startedDaysAgo = 5) =>
        EntryRules.ValidateUpdate(status, category, placement, note, Today.AddDays(-startedDaysAgo), Today);

    [Theory]
    [InlineData("registered")]
    [InlineData("withdrawn")]
    [InlineData("competed")]
    public void The_three_statuses_are_valid(string status) => Assert.Equal(0, Update(status).Count);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("won")]
    [InlineData("Competed")]
    public void Any_other_status_is_refused(string? status) => Assert.True(Update(status).ContainsKey("status"));

    [Fact] public void Someone_who_competed_may_have_a_placement_and_a_note() => Assert.Equal(0, Update("competed", 3, "Brončana medalja").Count);
    [Fact] public void A_placement_needs_competed() => Assert.True(Update("registered", 3).ContainsKey("status"));
    [Fact] public void A_withdrawn_member_has_no_result() => Assert.True(Update("withdrawn", note: "pao").ContainsKey("status"));
    [Fact] public void A_blank_note_is_not_a_result() => Assert.Equal(0, Update("registered", note: "   ").Count);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000)]
    public void The_placement_must_be_between_1_and_999(int placement) => Assert.True(Update("competed", placement).ContainsKey("placement"));

    [Theory]
    [InlineData(1)]
    [InlineData(999)]
    public void The_edges_of_the_placement_range_are_fine(int placement) => Assert.Equal(0, Update("competed", placement).Count);

    [Fact] public void Nobody_competed_before_the_competition_began() => Assert.True(Update("competed", startedDaysAgo: -1).ContainsKey("status"));
    [Fact] public void On_the_first_day_a_member_may_already_have_competed() => Assert.Equal(0, Update("competed", startedDaysAgo: 0).Count);
    [Fact] public void A_member_can_be_registered_for_a_future_competition() => Assert.Equal(0, Update("registered", startedDaysAgo: -30).Count);

    [Fact] public void The_note_and_category_have_limits()
    {
        Assert.Equal(0, Update("competed", note: new string('a', 500), category: new string('b', 100)).Count);
        Assert.True(Update("competed", note: new string('a', 501)).ContainsKey("resultNote"));
        Assert.True(Update("registered", category: new string('b', 101)).ContainsKey("category"));
    }

    // ----- what a member's own screen highlights
    [Fact] public void A_member_who_is_in_order_has_nothing_to_fix() =>
        Assert.Equal(0, AttentionRules.For(MembershipStanding.Active, MembershipStanding.Active, true).Count);

    [Fact] public void A_missing_consent_is_highlighted() =>
        Assert.Equal(AttentionItem.Consent, AttentionRules.For(MembershipStanding.Active, MembershipStanding.Active, false)[0]);

    [Theory]
    [InlineData(MembershipStanding.None)]
    [InlineData(MembershipStanding.ExpiringSoon)]
    [InlineData(MembershipStanding.Expired)]
    public void Anything_but_an_active_membership_is_highlighted(MembershipStanding standing) =>
        Assert.Equal(AttentionItem.Membership, AttentionRules.For(standing, MembershipStanding.Active, true)[0]);

    [Theory]
    [InlineData(MembershipStanding.None)]
    [InlineData(MembershipStanding.ExpiringSoon)]
    [InlineData(MembershipStanding.Expired)]
    public void Anything_but_a_valid_medical_exam_is_highlighted(MembershipStanding standing) =>
        Assert.Equal(AttentionItem.MedicalExam, AttentionRules.For(MembershipStanding.Active, standing, true)[0]);

    [Fact] public void Everything_wrong_is_highlighted_in_a_fixed_order()
    {
        var items = AttentionRules.For(MembershipStanding.Expired, MembershipStanding.None, false);
        Assert.Equal(3, items.Count);
        Assert.Equal(AttentionItem.Membership, items[0]);
        Assert.Equal(AttentionItem.MedicalExam, items[1]);
        Assert.Equal(AttentionItem.Consent, items[2]);
    }
}
