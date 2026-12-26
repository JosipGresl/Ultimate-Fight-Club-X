using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UfcX.Api.Audit;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Fees;
using UfcX.Core.Payments;

namespace UfcX.Api.Fees;

public static class FeeEndpoints
{
    public static void MapFeeEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/fee-plans", ListPlans);
        api.MapPost("/fee-plans", CreatePlan);
        api.MapPut("/fee-plans/{planId:long}", UpdatePlan);
        api.MapGet("/memberships", ListMemberships);
        api.MapGet("/members/{memberId:long}/membership", GetMembership);
        api.MapPost("/members/{memberId:long}/membership-periods", CreatePeriod);
        api.MapPost("/membership-periods/{periodId:long}/cash-payment", PayCash);
    }

    private static IResult Problem(string title, int status) => Results.Problem(title: title, statusCode: status);

    private static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static FeePlanSummary ToSummary(FeePlan p) =>
        new(p.Id, p.Name, p.MinSports, p.MaxSports, p.Amount, p.Currency, p.PeriodMonths, p.ValidFrom, p.ValidUntil);

    private static FeePlanInfo ToInfo(FeePlan p) =>
        new(p.Id, p.MinSports, p.MaxSports, p.Amount, p.Currency, p.PeriodMonths, p.ValidFrom, p.ValidUntil);

    private static PeriodInfo ToInfo(MembershipPeriod p, bool showMoney) =>
        new(p.Id, p.ValidFrom, p.ValidUntil, p.Status, p.SportsCount,
            showMoney ? p.AmountDue : null, showMoney ? p.Currency : null);

    // ----- plans ---------------------------------------------------------------------------

    private static async Task<IResult> ListPlans(UfcxDbContext db, ClaimsPrincipal user, TimeProvider time, bool includeEnded = false)
    {
        if (!FeeAccess.CanSeeAmounts(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var today = await ClubClock.TodayAsync(db, clubId, time);
        var plans = await db.FeePlans.AsNoTracking()
            .Where(p => p.ClubId == clubId && (includeEnded || p.ValidUntil == null || p.ValidUntil >= today))
            .OrderBy(p => p.MinSports).ThenBy(p => p.ValidFrom).ThenBy(p => p.Id)
            .ToListAsync();
        return Results.Ok(plans.Select(ToSummary).ToList());
    }

    private const int MaxSportsPerPlan = 100;

    /// <summary>The same checks for a new plan and for a changed one. Returns the problem, or null when the values are fine.</summary>
    private static IResult? CheckPlan(string name, int minSports, int? maxSports, decimal amount,
        DateOnly validFrom, DateOnly? validUntil, int months)
    {
        if (name.Length is 0 or > 120) return Invalid("name", "Naziv je obavezan (najviše 120 znakova).");
        if (minSports < 1) return Invalid("minSports", "Najmanje 1 sport.");
        if (minSports > MaxSportsPerPlan) return Invalid("minSports", $"Najviše {MaxSportsPerPlan} sportova.");
        if (maxSports is { } max && max < minSports) return Invalid("maxSports", "Najviše ne može biti manje od najmanje.");
        if (maxSports is > MaxSportsPerPlan) return Invalid("maxSports", $"Najviše {MaxSportsPerPlan} sportova.");
        if (amount <= 0 || amount > 10_000) return Invalid("amount", "Iznos mora biti veći od 0.");
        if (validUntil is { } until && until < validFrom) return Invalid("validUntil", "Kraj ne može biti prije početka.");
        if (months is < 1 or > 24) return Invalid("periodMonths", "Trajanje od 1 do 24 mjeseca.");
        return null;
    }

    private static IResult OverlappingPlan() =>
        Problem("Postoji cjenik za isti broj sportova koji se preklapa u vremenu.", StatusCodes.Status409Conflict);

    private static async Task<IResult> CreatePlan(
        CreateFeePlanRequest request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!FeeAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var name = request.Name?.Trim() ?? "";
        var amount = decimal.Round(request.Amount, 2);   // checked after rounding: 0.004 would become 0.00
        var months = request.PeriodMonths ?? 1;
        var problem = CheckPlan(name, request.MinSports, request.MaxSports, amount, request.ValidFrom, request.ValidUntil, months);
        if (problem is not null) return problem;

        var plan = new FeePlan
        {
            ClubId = user.GetClubId(), Name = name,
            MinSports = (short)request.MinSports, MaxSports = (short?)request.MaxSports,
            Amount = amount, PeriodMonths = (short)months,
            ValidFrom = request.ValidFrom, ValidUntil = request.ValidUntil
        };
        await using var tx = await db.Database.BeginTransactionAsync();
        db.FeePlans.Add(plan);

        try
        {
            await db.SaveChangesAsync();   // the audit line needs the id
            db.Audit(http, user, time, "fee_plan.create", "fee_plan", plan.Id);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        { return OverlappingPlan(); }

        return Results.Created($"/api/fee-plans/{plan.Id}", ToSummary(plan));
    }

    /// <summary>
    /// Changes a plan, also to end it (set ValidUntil). The currency stays as it was. Periods already issued keep the
    /// price they were issued at, because the price is copied into each period.
    /// </summary>
    private static async Task<IResult> UpdatePlan(
        long planId, UpdateFeePlanRequest request, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!FeeAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var plan = await db.FeePlans.FirstOrDefaultAsync(p => p.Id == planId && p.ClubId == clubId);
        if (plan is null) return Results.NotFound();

        var name = request.Name?.Trim() ?? "";
        var amount = decimal.Round(request.Amount, 2);
        var months = request.PeriodMonths ?? plan.PeriodMonths;
        var problem = CheckPlan(name, request.MinSports, request.MaxSports, amount, request.ValidFrom, request.ValidUntil, months);
        if (problem is not null) return problem;

        plan.Name = name;
        plan.MinSports = (short)request.MinSports;
        plan.MaxSports = (short?)request.MaxSports;
        plan.Amount = amount;
        plan.PeriodMonths = (short)months;
        plan.ValidFrom = request.ValidFrom;
        plan.ValidUntil = request.ValidUntil;
        db.Audit(http, user, time, "fee_plan.update", "fee_plan", plan.Id);

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        { return OverlappingPlan(); }

        return Results.Ok(ToSummary(plan));
    }

    // ----- the overview of the whole club -----------------------------------------------------

    /// <summary>
    /// Where the membership of every current member stands, in one call (so a screen does not need one call per member).
    /// Who is listed follows the member list: an admin sees everyone, a trainer only the members of their own groups.
    /// </summary>
    private static async Task<IResult> ListMemberships(UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        var roles = user.GetRoles();
        if (!FeeAccess.CanSeeOverview(roles)) return Results.Forbid();

        var clubId = user.GetClubId();
        var today = await ClubClock.TodayAsync(db, clubId, time);
        var warnDays = (await db.ClubSettings.Where(s => s.ClubId == clubId)
            .Select(s => s.MembershipReminderDays).FirstOrDefaultAsync())?.Max() ?? 7;

        var members = await MemberEndpoints.Visible(db, user).AsNoTracking()
            .Where(m => m.LeftOn == null)
            .OrderBy(m => m.FullName)
            .Select(m => new { m.Id, m.FullName })
            .ToListAsync();
        var ids = members.Select(m => m.Id).ToList();

        var periods = (await db.MembershipPeriods.AsNoTracking()
            .Where(p => p.ClubId == clubId && ids.Contains(p.MemberId) && p.Status != PeriodStatus.Cancelled)
            .ToListAsync())
            .ToLookup(p => p.MemberId);
        var showMoney = FeeAccess.CanSeeAmounts(roles);

        var rows = members.Select(m =>
        {
            var own = periods[m.Id].ToList();
            DateOnly? paidUntil = own.Where(p => p.Status == PeriodStatus.Paid).Select(p => (DateOnly?)p.ValidUntil).Max();
            var pending = own.Where(p => p.Status == PeriodStatus.Pending).OrderByDescending(p => p.ValidFrom).FirstOrDefault();
            return new MembershipOverviewRow(
                m.Id, m.FullName,
                PeriodRules.Standing(today, paidUntil, warnDays).ToString(),
                paidUntil,
                PeriodRules.DaysLeft(today, paidUntil),
                pending is null ? null : ToInfo(pending, showMoney));
        }).ToList();

        return Results.Ok(rows);
    }

    // ----- a member's membership -----------------------------------------------------------

    private static async Task<IResult> GetMembership(
        long memberId, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        if (!await MemberEndpoints.Visible(db, user).AnyAsync(m => m.Id == memberId)) return Results.NotFound();

        var clubId = user.GetClubId();
        var today = await ClubClock.TodayAsync(db, clubId, time);
        var warnDays = (await db.ClubSettings.Where(s => s.ClubId == clubId)
            .Select(s => s.MembershipReminderDays).FirstOrDefaultAsync())?.Max() ?? 7;

        var periods = await db.MembershipPeriods.AsNoTracking()
            .Where(p => p.ClubId == clubId && p.MemberId == memberId && p.Status != PeriodStatus.Cancelled)
            .ToListAsync();

        DateOnly? paidUntil = periods.Where(p => p.Status == PeriodStatus.Paid)
            .Select(p => (DateOnly?)p.ValidUntil).Max();
        var pending = periods.Where(p => p.Status == PeriodStatus.Pending).OrderByDescending(p => p.ValidFrom).FirstOrDefault();
        var showMoney = FeeAccess.CanSeeAmounts(user.GetRoles());

        return Results.Ok(new MembershipStatus(
            memberId,
            PeriodRules.Standing(today, paidUntil, warnDays).ToString(),
            paidUntil,
            PeriodRules.DaysLeft(today, paidUntil),
            pending is null ? null : ToInfo(pending, showMoney)));
    }

    private static async Task<IResult> CreatePeriod(
        long memberId, UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        if (!FeeAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId && m.ClubId == clubId);
        if (member is null) return Results.NotFound();
        if (member.LeftOn is not null) return Problem("Član je otišao iz kluba.", StatusCodes.Status409Conflict);

        if (await db.MembershipPeriods.AnyAsync(p => p.ClubId == clubId && p.MemberId == memberId && p.Status == PeriodStatus.Pending))
            return Problem("Član već ima neplaćenu članarinu.", StatusCodes.Status409Conflict);

        var today = await ClubClock.TodayAsync(db, clubId, time);

        // The number of different sports the member trains right now decides the price.
        var sportIds = await db.GroupMemberships
            .Where(gm => gm.ClubId == clubId && gm.MemberId == memberId && gm.JoinedOn <= today && (gm.LeftOn == null || gm.LeftOn >= today))
            .Select(gm => gm.Group.SportId)
            .ToListAsync();
        var sports = FeePlanSelector.CountDistinctSports(sportIds);
        if (sports == 0) return Problem("Član ne trenira nijedan sport; prvo ga dodaj u grupu.", StatusCodes.Status409Conflict);

        var plans = await db.FeePlans.AsNoTracking().Where(p => p.ClubId == clubId).ToListAsync();
        var chosen = FeePlanSelector.Select(plans.Select(ToInfo), sports, today);
        if (chosen is null) return Problem("Nema cjenika za ovaj broj sportova.", StatusCodes.Status409Conflict);

        var lastPaid = await db.MembershipPeriods
            .Where(p => p.ClubId == clubId && p.MemberId == memberId && p.Status == PeriodStatus.Paid)
            .Select(p => (DateOnly?)p.ValidUntil).MaxAsync();
        var (from, until) = PeriodRules.Next(today, lastPaid, chosen.PeriodMonths);

        // The price is copied into the period, so a later price change never alters what was agreed.
        var period = new MembershipPeriod
        {
            ClubId = clubId, MemberId = memberId, PlanId = chosen.Id, SportsCount = (short)sports,
            ValidFrom = from, ValidUntil = until, AmountDue = chosen.Amount, Currency = chosen.Currency,
            Status = PeriodStatus.Pending
        };
        db.MembershipPeriods.Add(period);

        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        { return Problem("Razdoblje se preklapa s postojećim.", StatusCodes.Status409Conflict); }

        return Results.Created($"/api/members/{memberId}/membership", ToInfo(period, showMoney: true));
    }

    private static async Task<IResult> PayCash(
        long periodId, UfcxDbContext db, HttpContext http, ClaimsPrincipal user, TimeProvider time)
    {
        if (!FeeAccess.CanManage(user.GetRoles())) return Results.Forbid();

        var clubId = user.GetClubId();
        var period = await db.MembershipPeriods.FirstOrDefaultAsync(p => p.Id == periodId && p.ClubId == clubId);
        if (period is null) return Results.NotFound();
        if (period.Status != PeriodStatus.Pending)
            return Problem("Ovo razdoblje nije na čekanju za uplatu.", StatusCodes.Status409Conflict);

        await using var tx = await db.Database.BeginTransactionAsync();

        // A period has at most one open payment. If the member started paying by card and never finished,
        // that attempt is closed first (a late "success" for it is then flagged, not applied). A fresh attempt
        // is left alone: the member may be paying right now.
        var open = await db.Payments.FirstOrDefaultAsync(p => p.MembershipPeriodId == periodId && p.Status == PaymentStatus.Pending);
        if (open is not null)
        {
            if (!PaymentRules.IsStale(open.CreatedAt, time.GetUtcNow()))
                return Problem("Član upravo plaća karticom. Pokušaj ponovno za nekoliko minuta.", StatusCodes.Status409Conflict);

            open.Status = PaymentStatus.Cancelled;
            await db.SaveChangesAsync();   // closed first, so the unique index lets the cash payment in
        }

        db.Payments.Add(new Payment
        {
            ClubId = clubId, MembershipPeriodId = period.Id, Amount = period.AmountDue, Currency = period.Currency,
            Method = PaymentMethod.Cash, Status = PaymentStatus.Succeeded, PaidAt = time.GetUtcNow(),
            RecordedByUserId = user.GetUserId()
        });
        period.Status = PeriodStatus.Paid;
        db.Audit(http, user, time, "payment.cash", "membership_period", period.Id);

        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Problem("Za ovo razdoblje već postoji uplata.", StatusCodes.Status409Conflict); }

        return Results.Ok(ToInfo(period, showMoney: true));
    }
}
