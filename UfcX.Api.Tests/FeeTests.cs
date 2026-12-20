using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using UfcX.Api.Auth;
using UfcX.Api.Domain;
using UfcX.Api.Fees;
using UfcX.Core.Auth;

namespace UfcX.Api.Tests;

/// <summary>
/// Fee plans may not overlap inside a club, so every test works in its own new club.
/// </summary>
[Collection(ApiCollection.Name)]
public class FeeTests(ApiFixture fixture)
{
    private const string Password = "correct-horse-battery";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@test.example";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private sealed record TestClub(long Id, HttpClient Admin);

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = fixture.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    /// <summary>A new club with an admin and, optionally, the 50 / 60 EUR plans.</summary>
    private async Task<TestClub> NewClubAsync(bool withPlans = true)
    {
        var clubId = await fixture.WithDbAsync(async db =>
        {
            var club = new Club { Name = $"Club {Guid.NewGuid():N}" };
            db.Clubs.Add(club);
            await db.SaveChangesAsync();

            if (withPlans)
            {
                db.FeePlans.AddRange(
                    new FeePlan { ClubId = club.Id, Name = "One sport", MinSports = 1, MaxSports = 1, Amount = 50m, ValidFrom = Today.AddYears(-1) },
                    new FeePlan { ClubId = club.Id, Name = "Several sports", MinSports = 2, MaxSports = null, Amount = 60m, ValidFrom = Today.AddYears(-1) });
                await db.SaveChangesAsync();
            }
            return club.Id;
        });

        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Admin, clubId);
        return new TestClub(clubId, await SignInAsync(email));
    }

    private Task<long> NewMemberAsync(long clubId) => fixture.WithDbAsync(async db =>
    {
        var member = new Member { ClubId = clubId, FullName = $"Member {Guid.NewGuid():N}", DateOfBirth = new DateOnly(1995, 5, 5), JoinedOn = Today.AddMonths(-2) };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member.Id;
    });

    /// <summary>A group of a new sport.</summary>
    private Task<(long SportId, long GroupId)> NewGroupAsync(long clubId, long? existingSportId = null) =>
        fixture.WithDbAsync(async db =>
        {
            var sportId = existingSportId;
            if (sportId is null)
            {
                var sport = new Sport { ClubId = clubId, Name = $"Sport {Guid.NewGuid():N}" };
                db.Sports.Add(sport);
                await db.SaveChangesAsync();
                sportId = sport.Id;
            }
            var group = new TrainingGroup { ClubId = clubId, SportId = sportId.Value, Name = $"Group {Guid.NewGuid():N}" };
            db.TrainingGroups.Add(group);
            await db.SaveChangesAsync();
            return (sportId.Value, group.Id);
        });

    private Task JoinAsync(long clubId, long memberId, long groupId) => fixture.WithDbAsync(async db =>
    {
        db.GroupMemberships.Add(new GroupMembership { ClubId = clubId, GroupId = groupId, MemberId = memberId, JoinedOn = Today.AddMonths(-1) });
        await db.SaveChangesAsync();
    });

    private async Task<long> MemberTrainingAsync(long clubId, int differentSports)
    {
        var memberId = await NewMemberAsync(clubId);
        for (var i = 0; i < differentSports; i++)
            await JoinAsync(clubId, memberId, (await NewGroupAsync(clubId)).GroupId);
        return memberId;
    }

    /// <summary>An online payment the member started and never finished.</summary>
    private Task AddUnfinishedCardPaymentAsync(long clubId, long periodId, DateTimeOffset startedAt) => fixture.WithDbAsync(async db =>
    {
        db.Payments.Add(new Payment
        {
            ClubId = clubId, MembershipPeriodId = periodId, Amount = 50m, Method = PaymentMethod.Card,
            Provider = "test-provider", ProviderPaymentId = $"pay_{Guid.NewGuid():N}",
            Status = PaymentStatus.Pending, CreatedAt = startedAt
        });
        await db.SaveChangesAsync();
    });

    private static async Task<PeriodInfo> IssueAsync(HttpClient admin, long memberId)
    {
        var response = await admin.PostAsync($"/api/members/{memberId}/membership-periods", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PeriodInfo>())!;
    }

    // ----- price follows the number of different sports -------------------------------------

    [Fact]
    public async Task One_sport_costs_50_and_two_different_sports_cost_60()
    {
        var club = await NewClubAsync();
        var one = await IssueAsync(club.Admin, await MemberTrainingAsync(club.Id, 1));
        var two = await IssueAsync(club.Admin, await MemberTrainingAsync(club.Id, 2));

        Assert.Equal(50m, one.AmountDue);
        Assert.Equal(1, one.SportsCount);
        Assert.Equal(60m, two.AmountDue);
        Assert.Equal(2, two.SportsCount);
    }

    [Fact]
    public async Task Two_groups_of_the_same_sport_still_cost_the_one_sport_price()
    {
        var club = await NewClubAsync();
        var memberId = await NewMemberAsync(club.Id);
        var (sportId, firstGroup) = await NewGroupAsync(club.Id);
        var (_, secondGroup) = await NewGroupAsync(club.Id, sportId);
        await JoinAsync(club.Id, memberId, firstGroup);
        await JoinAsync(club.Id, memberId, secondGroup);

        var period = await IssueAsync(club.Admin, memberId);

        Assert.Equal(50m, period.AmountDue);
        Assert.Equal(1, period.SportsCount);
    }

    [Fact]
    public async Task A_member_who_trains_no_sport_gets_no_period()
    {
        var club = await NewClubAsync();
        var memberId = await NewMemberAsync(club.Id);

        var response = await club.Admin.PostAsync($"/api/members/{memberId}/membership-periods", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task A_club_without_a_fitting_plan_cannot_issue_a_period()
    {
        var club = await NewClubAsync(withPlans: false);
        var memberId = await MemberTrainingAsync(club.Id, 1);

        var response = await club.Admin.PostAsync($"/api/members/{memberId}/membership-periods", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task A_member_with_an_unpaid_period_cannot_get_a_second_one()
    {
        var club = await NewClubAsync();
        var memberId = await MemberTrainingAsync(club.Id, 1);
        await IssueAsync(club.Admin, memberId);

        var again = await club.Admin.PostAsync($"/api/members/{memberId}/membership-periods", null);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    // ----- paying ---------------------------------------------------------------------------

    [Fact]
    public async Task A_cash_payment_makes_the_membership_active_until_the_end_of_the_period()
    {
        var club = await NewClubAsync();
        var memberId = await MemberTrainingAsync(club.Id, 1);
        var before = await club.Admin.GetFromJsonAsync<MembershipStatus>($"/api/members/{memberId}/membership");
        var period = await IssueAsync(club.Admin, memberId);

        var paid = await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null);
        var after = await club.Admin.GetFromJsonAsync<MembershipStatus>($"/api/members/{memberId}/membership");

        Assert.Equal("None", before!.Standing);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal(period.ValidUntil, after!.PaidUntil);
        Assert.Null(after.Pending);
        Assert.NotEqual("None", after.Standing);
        Assert.NotEqual("Expired", after.Standing);
    }

    [Fact]
    public async Task A_period_cannot_be_paid_twice()
    {
        var club = await NewClubAsync();
        var period = await IssueAsync(club.Admin, await MemberTrainingAsync(club.Id, 1));
        await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null);

        var second = await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Renewing_continues_the_day_after_the_paid_period_ends()
    {
        var club = await NewClubAsync();
        var memberId = await MemberTrainingAsync(club.Id, 1);
        var first = await IssueAsync(club.Admin, memberId);
        await club.Admin.PostAsync($"/api/membership-periods/{first.Id}/cash-payment", null);

        var second = await IssueAsync(club.Admin, memberId);

        Assert.Equal(first.ValidUntil.AddDays(1), second.ValidFrom);
    }

    [Fact]
    public async Task A_price_change_does_not_change_a_period_that_was_already_issued()
    {
        var club = await NewClubAsync();
        var period = await IssueAsync(club.Admin, await MemberTrainingAsync(club.Id, 1));

        await fixture.WithDbAsync(async db =>
        {
            foreach (var plan in db.FeePlans.Where(p => p.ClubId == club.Id)) plan.Amount += 10m;
            await db.SaveChangesAsync();
        });
        var paid = await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null);
        var info = await paid.Content.ReadFromJsonAsync<PeriodInfo>();

        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal(50m, info!.AmountDue);
    }

    // ----- plans ----------------------------------------------------------------------------

    [Fact]
    public async Task An_overlapping_plan_for_the_same_number_of_sports_is_refused()
    {
        var club = await NewClubAsync();
        var overlapping = new CreateFeePlanRequest("Duplicate", 1, 1, 45m, Today, null, null);

        var response = await club.Admin.PostAsJsonAsync("/api/fee-plans", overlapping);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task A_plan_must_have_sensible_values()
    {
        var club = await NewClubAsync(withPlans: false);

        Assert.Equal(HttpStatusCode.BadRequest, (await club.Admin.PostAsJsonAsync("/api/fee-plans", new CreateFeePlanRequest("A", 1, 1, 0m, Today, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await club.Admin.PostAsJsonAsync("/api/fee-plans", new CreateFeePlanRequest("A", 3, 2, 10m, Today, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await club.Admin.PostAsJsonAsync("/api/fee-plans", new CreateFeePlanRequest("A", 1, 1, 50m, Today, null, null))).StatusCode);
    }

    // ----- who may see and do what ----------------------------------------------------------

    [Fact]
    public async Task A_trainer_sees_the_standing_but_not_the_amounts_and_cannot_manage_fees()
    {
        var club = await NewClubAsync();
        var memberId = await MemberTrainingAsync(club.Id, 1);
        await IssueAsync(club.Admin, memberId);

        var email = NewEmail();
        var trainerId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Trainer, club.Id);
        await fixture.WithDbAsync(async db =>
        {
            var groupId = db.GroupMemberships.Where(gm => gm.MemberId == memberId).Select(gm => gm.GroupId).First();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = club.Id, GroupId = groupId, UserId = trainerId });
            await db.SaveChangesAsync();
        });
        var trainer = await SignInAsync(email);

        var status = await trainer.GetFromJsonAsync<MembershipStatus>($"/api/members/{memberId}/membership");

        Assert.NotNull(status!.Pending);
        Assert.Null(status.Pending!.AmountDue);
        Assert.Null(status.Pending.Currency);
        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.GetAsync("/api/fee-plans")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.PostAsync($"/api/members/{memberId}/membership-periods", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await trainer.PostAsync($"/api/membership-periods/{status.Pending.Id}/cash-payment", null)).StatusCode);
    }

    [Fact]
    public async Task A_member_sees_their_own_amount_due_but_not_someone_elses_membership()
    {
        var club = await NewClubAsync();
        var own = await MemberTrainingAsync(club.Id, 1);
        var other = await MemberTrainingAsync(club.Id, 1);
        await IssueAsync(club.Admin, own);

        var email = NewEmail();
        var userId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Member, club.Id);
        await fixture.WithDbAsync(async db =>
        {
            db.MemberUserLinks.Add(new MemberUserLink { ClubId = club.Id, MemberId = own, UserId = userId, AccessAs = ClubRoles.Member });
            await db.SaveChangesAsync();
        });
        var client = await SignInAsync(email);

        var status = await client.GetFromJsonAsync<MembershipStatus>($"/api/members/{own}/membership");

        Assert.Equal(50m, status!.Pending!.AmountDue);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/members/{other}/membership")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/members/{own}/membership-periods", null)).StatusCode);
    }

    [Fact]
    public async Task An_admin_of_another_club_cannot_touch_this_clubs_fees()
    {
        var club = await NewClubAsync();
        var other = await NewClubAsync();
        var memberId = await MemberTrainingAsync(club.Id, 1);
        var period = await IssueAsync(club.Admin, memberId);

        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync($"/api/members/{memberId}/membership")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PostAsync($"/api/members/{memberId}/membership-periods", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null)).StatusCode);
    }

    // ----- cash while an online payment is unfinished ------------------------------------------

    [Fact]
    public async Task Cash_closes_a_stale_unfinished_card_payment_and_marks_the_period_paid()
    {
        var club = await NewClubAsync();
        var memberId = await MemberTrainingAsync(club.Id, 1);
        var period = await IssueAsync(club.Admin, memberId);
        await AddUnfinishedCardPaymentAsync(club.Id, period.Id, DateTimeOffset.UtcNow.AddHours(-3));

        var response = await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var statuses = await fixture.WithDbAsync(db => Task.FromResult(
            db.Payments.Where(p => p.MembershipPeriodId == period.Id).ToDictionary(p => p.Method, p => p.Status)));
        Assert.Equal(PaymentStatus.Cancelled, statuses[PaymentMethod.Card]);
        Assert.Equal(PaymentStatus.Succeeded, statuses[PaymentMethod.Cash]);
        var status = await club.Admin.GetFromJsonAsync<MembershipStatus>($"/api/members/{memberId}/membership");
        Assert.Equal("Active", status!.Standing);
        Assert.Null(status.Pending);
    }

    [Fact]
    public async Task Cash_is_refused_while_a_fresh_card_payment_may_still_be_in_progress()
    {
        var club = await NewClubAsync();
        var memberId = await MemberTrainingAsync(club.Id, 1);
        var period = await IssueAsync(club.Admin, memberId);
        await AddUnfinishedCardPaymentAsync(club.Id, period.Id, DateTimeOffset.UtcNow.AddMinutes(-1));

        var response = await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var status = await club.Admin.GetFromJsonAsync<MembershipStatus>($"/api/members/{memberId}/membership");
        Assert.NotNull(status!.Pending);                       // still waiting for the payment
        var methods = await fixture.WithDbAsync(db => Task.FromResult(
            db.Payments.Where(p => p.MembershipPeriodId == period.Id).Select(p => p.Method + ":" + p.Status).ToList()));
        Assert.Equal(["card:pending"], methods);               // nothing was changed
    }

    // ----- the overview of the club ----------------------------------------------------------

    [Fact]
    public async Task The_overview_lists_current_members_with_their_standing()
    {
        var club = await NewClubAsync();
        var never = await MemberTrainingAsync(club.Id, 1);
        var paid = await MemberTrainingAsync(club.Id, 1);
        var waiting = await MemberTrainingAsync(club.Id, 1);
        var left = await MemberTrainingAsync(club.Id, 1);

        var period = await IssueAsync(club.Admin, paid);
        Assert.Equal(HttpStatusCode.OK, (await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null)).StatusCode);
        await IssueAsync(club.Admin, waiting);
        await fixture.WithDbAsync(async db =>
        {
            db.Members.Single(m => m.Id == left).LeftOn = Today.AddDays(-1);
            await db.SaveChangesAsync();
        });

        var rows = await club.Admin.GetFromJsonAsync<List<MembershipOverviewRow>>("/api/memberships");

        Assert.Equal(3, rows!.Count);
        Assert.DoesNotContain(rows, r => r.MemberId == left);
        Assert.Equal("None", rows.Single(r => r.MemberId == never).Standing);
        var paidRow = rows.Single(r => r.MemberId == paid);
        Assert.Equal("Active", paidRow.Standing);
        Assert.Equal(period.ValidUntil, paidRow.PaidUntil);
        Assert.Null(paidRow.Pending);
        var waitingRow = rows.Single(r => r.MemberId == waiting);
        Assert.Equal("None", waitingRow.Standing);
        Assert.Equal(50m, waitingRow.Pending!.AmountDue);
    }

    [Fact]
    public async Task The_overview_does_not_list_members_of_another_club()
    {
        var club = await NewClubAsync();
        var other = await NewClubAsync();
        var mine = await MemberTrainingAsync(club.Id, 1);
        var theirs = await MemberTrainingAsync(other.Id, 1);

        var rows = await club.Admin.GetFromJsonAsync<List<MembershipOverviewRow>>("/api/memberships");

        Assert.Contains(rows!, r => r.MemberId == mine);
        Assert.DoesNotContain(rows!, r => r.MemberId == theirs);
    }

    [Fact]
    public async Task A_trainer_sees_the_overview_only_for_their_own_groups_and_without_amounts()
    {
        var club = await NewClubAsync();
        var inGroup = await MemberTrainingAsync(club.Id, 1);
        var outside = await MemberTrainingAsync(club.Id, 1);
        await IssueAsync(club.Admin, inGroup);

        var email = NewEmail();
        var trainerId = await fixture.AddUserInClubAsync(email, Password, ClubRoles.Trainer, club.Id);
        await fixture.WithDbAsync(async db =>
        {
            var groupId = db.GroupMemberships.Where(gm => gm.MemberId == inGroup).Select(gm => gm.GroupId).First();
            db.GroupTrainers.Add(new GroupTrainer { ClubId = club.Id, GroupId = groupId, UserId = trainerId });
            await db.SaveChangesAsync();
        });
        var trainer = await SignInAsync(email);

        var rows = await trainer.GetFromJsonAsync<List<MembershipOverviewRow>>("/api/memberships");

        var row = Assert.Single(rows!);
        Assert.Equal(inGroup, row.MemberId);
        Assert.NotNull(row.Pending);
        Assert.Null(row.Pending!.AmountDue);
        Assert.DoesNotContain(rows!, r => r.MemberId == outside);
    }

    [Fact]
    public async Task A_member_cannot_see_the_overview()
    {
        var club = await NewClubAsync();
        var email = NewEmail();
        await fixture.AddUserInClubAsync(email, Password, ClubRoles.Member, club.Id);
        var member = await SignInAsync(email);

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/memberships")).StatusCode);
    }

    // ----- changing and ending plans ----------------------------------------------------------

    private static async Task<List<FeePlanSummary>> PlansAsync(HttpClient admin, bool includeEnded = false) =>
        (await admin.GetFromJsonAsync<List<FeePlanSummary>>($"/api/fee-plans?includeEnded={(includeEnded ? "true" : "false")}"))!;

    /// <summary>The plan as it is, with only the given parts changed (maxSports: null means "no upper limit").</summary>
    private static UpdateFeePlanRequest Change(FeePlanSummary plan, string? name = null, int? minSports = null,
        int? maxSports = -1, decimal? amount = null, DateOnly? validUntil = null, int? periodMonths = null) =>
        new(name ?? plan.Name, minSports ?? plan.MinSports, maxSports == -1 ? plan.MaxSports : maxSports,
            amount ?? plan.Amount, plan.ValidFrom, validUntil ?? plan.ValidUntil, periodMonths);

    [Fact]
    public async Task An_admin_can_change_a_plan_and_new_periods_use_the_new_price()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);

        var response = await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, name: "Jedan sport", amount: 55.5m, periodMonths: 3));
        var changed = await response.Content.ReadFromJsonAsync<FeePlanSummary>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Jedan sport", changed!.Name);
        Assert.Equal(55.5m, changed.Amount);
        Assert.Equal(3, changed.PeriodMonths);
        Assert.Equal("EUR", changed.Currency);
        var period = await IssueAsync(club.Admin, await MemberTrainingAsync(club.Id, 1));
        Assert.Equal(55.5m, period.AmountDue);
    }

    [Fact]
    public async Task Editing_a_plan_does_not_change_the_price_of_a_period_that_was_already_issued()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);
        var period = await IssueAsync(club.Admin, await MemberTrainingAsync(club.Id, 1));

        await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, amount: 70m));
        var paid = await club.Admin.PostAsync($"/api/membership-periods/{period.Id}/cash-payment", null);
        var info = await paid.Content.ReadFromJsonAsync<PeriodInfo>();

        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal(50m, info!.AmountDue);
    }

    [Fact]
    public async Task The_price_is_rounded_to_cents_and_a_price_that_rounds_to_zero_is_refused()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);

        var rounded = await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, amount: 49.999m));
        var tiny = await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, amount: 0.004m));
        var tinyNew = await club.Admin.PostAsJsonAsync("/api/fee-plans", new CreateFeePlanRequest("Tiny", 5, 5, 0.004m, Today, null, null));

        Assert.Equal(50m, (await rounded.Content.ReadFromJsonAsync<FeePlanSummary>())!.Amount);
        Assert.Equal(HttpStatusCode.BadRequest, tiny.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tinyNew.StatusCode);
    }

    [Fact]
    public async Task An_ended_plan_is_hidden_unless_asked_for_and_no_longer_prices_new_periods()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);

        var ended = await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, validUntil: Today.AddDays(-1)));

        Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        Assert.False((await PlansAsync(club.Admin)).Any(p => p.Id == one.Id));
        Assert.True((await PlansAsync(club.Admin, includeEnded: true)).Any(p => p.Id == one.Id));
        var memberId = await MemberTrainingAsync(club.Id, 1);
        Assert.Equal(HttpStatusCode.Conflict, (await club.Admin.PostAsync($"/api/members/{memberId}/membership-periods", null)).StatusCode);
    }

    [Fact]
    public async Task A_changed_plan_cannot_overlap_another_plan()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);

        // "One sport" (1) stretched to 1-2 sports would meet "Several sports" (2 or more) on the same days.
        var response = await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, maxSports: 2));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(1, (await PlansAsync(club.Admin)).Single(p => p.Id == one.Id).MaxSports);
    }

    [Fact]
    public async Task A_changed_plan_must_have_sensible_values()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);
        var url = $"/api/fee-plans/{one.Id}";

        var bad = new[]
        {
            Change(one, name: "   "),
            Change(one, name: new string('x', 121)),
            Change(one, amount: 0m),
            Change(one, amount: 10_001m),
            Change(one, minSports: 0),
            Change(one, minSports: 101, maxSports: null),
            Change(one, minSports: 3, maxSports: 2),
            Change(one, maxSports: 101),
            Change(one, validUntil: one.ValidFrom.AddDays(-1)),
            Change(one, periodMonths: 0),
            Change(one, periodMonths: 25)
        };
        foreach (var request in bad)
            Assert.Equal(HttpStatusCode.BadRequest, (await club.Admin.PutAsJsonAsync(url, request)).StatusCode);

        var unchanged = (await PlansAsync(club.Admin)).Single(p => p.Id == one.Id);
        Assert.Equal(one.Name, unchanged.Name);
        Assert.Equal(one.Amount, unchanged.Amount);
    }

    [Fact]
    public async Task Leaving_the_length_out_keeps_the_current_length()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);
        await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, periodMonths: 6));

        var again = await club.Admin.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, name: "Renamed", periodMonths: null));

        Assert.Equal(6, (await again.Content.ReadFromJsonAsync<FeePlanSummary>())!.PeriodMonths);
    }

    [Fact]
    public async Task A_plan_of_another_club_or_a_missing_plan_is_not_found_and_stays_untouched()
    {
        var club = await NewClubAsync();
        var other = await NewClubAsync();
        var theirs = (await PlansAsync(other.Admin)).Single(p => p.MaxSports == 1);

        var foreign = await club.Admin.PutAsJsonAsync($"/api/fee-plans/{theirs.Id}", Change(theirs, amount: 1m));
        var missing = await club.Admin.PutAsJsonAsync("/api/fee-plans/999999999", Change(theirs, amount: 1m));

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(50m, (await PlansAsync(other.Admin)).Single(p => p.Id == theirs.Id).Amount);
    }

    [Fact]
    public async Task A_trainer_or_a_member_cannot_change_a_plan()
    {
        var club = await NewClubAsync();
        var one = (await PlansAsync(club.Admin)).Single(p => p.MaxSports == 1);

        foreach (var role in new[] { ClubRoles.Trainer, ClubRoles.Member })
        {
            var email = NewEmail();
            await fixture.AddUserInClubAsync(email, Password, role, club.Id);
            var client = await SignInAsync(email);

            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/api/fee-plans/{one.Id}", Change(one, amount: 1m))).StatusCode);
        }

        Assert.Equal(50m, (await PlansAsync(club.Admin)).Single(p => p.Id == one.Id).Amount);
    }
}
