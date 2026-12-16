using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Dashboard;
using UfcX.Core.Fees;

namespace UfcX.Api.Dashboard;

public static class DashboardEndpoints
{
    public static void MapDashboardEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGroup("/api").RequireAuthorization().MapGet("/dashboard", Get);

    /// <summary>
    /// The figures for the staff overview screen, in one call. An admin sees the whole club including revenue;
    /// a trainer only the members and groups they run, and no amounts.
    /// </summary>
    private static async Task<IResult> Get(UfcxDbContext db, ClaimsPrincipal user, TimeProvider time)
    {
        var roles = user.GetRoles();
        if (!FeeAccess.CanSeeOverview(roles)) return Results.Forbid();

        var isAdmin = FeeAccess.CanManage(roles);
        var clubId = user.GetClubId();
        var userId = user.GetUserId();

        var zone = await ClubClock.ZoneAsync(db, clubId);
        DateOnly LocalDay(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        // The database accepts only UTC instants, so every boundary is converted before it goes into a query.
        DateTimeOffset StartOfDayUtc(DateOnly day)
        {
            var local = day.ToDateTime(TimeOnly.MinValue);
            return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        }

        var today = LocalDay(time.GetUtcNow());
        var since = today.AddDays(-ClubDashboardCalculator.InactiveAfterDays);

        // who: the same members the member list shows this account
        var members = await MemberEndpoints.Visible(db, user).AsNoTracking()
            .Where(m => m.LeftOn == null)
            .Select(m => new { m.Id, m.FullName, m.JoinedOn })
            .ToListAsync();
        var ids = members.Select(m => m.Id).ToList();

        // which groups: all active groups for an admin, the ones they run for a trainer
        var groups = await db.TrainingGroups.AsNoTracking()
            .Where(g => g.ClubId == clubId && g.IsActive &&
                        (isAdmin || db.GroupTrainers.Any(t => t.ClubId == clubId && t.UserId == userId && t.GroupId == g.Id)))
            .Select(g => new { g.Id, g.Name })
            .ToListAsync();
        var groupIds = groups.Select(g => g.Id).ToList();
        var groupName = groups.ToDictionary(g => g.Id, g => g.Name);

        var memberships = await db.GroupMemberships.AsNoTracking()
            .Where(gm => gm.ClubId == clubId && gm.LeftOn == null && groupIds.Contains(gm.GroupId) && ids.Contains(gm.MemberId))
            .Select(gm => new { gm.MemberId, gm.GroupId })
            .ToListAsync();

        var paidUntil = (await db.MembershipPeriods.AsNoTracking()
                .Where(p => p.ClubId == clubId && p.Status == PeriodStatus.Paid && ids.Contains(p.MemberId))
                .GroupBy(p => p.MemberId)
                .Select(g => new { MemberId = g.Key, Until = g.Max(p => p.ValidUntil) })
                .ToListAsync())
            .ToDictionary(x => x.MemberId, x => x.Until);

        var dashMembers = members.Select(m => new DashMember(
            m.Id, m.FullName, m.JoinedOn,
            paidUntil.TryGetValue(m.Id, out var until) ? until : null,
            string.Join(", ", memberships.Where(x => x.MemberId == m.Id).Select(x => groupName[x.GroupId]).Order(StringComparer.OrdinalIgnoreCase))))
            .ToList();

        var dashGroups = groups.Select(g => new DashGroup(g.Id, g.Name, memberships.Count(x => x.GroupId == g.Id))).ToList();

        // attendance of the last 30 days, and the last time each member was present
        var sinceUtc = StartOfDayUtc(since);
        var recent = (await db.Attendance.AsNoTracking()
                .Where(a => a.ClubId == clubId && ids.Contains(a.MemberId) && groupIds.Contains(a.Session.GroupId) && a.Session.StartsAt >= sinceUtc)
                .Select(a => new { a.MemberId, a.Session.GroupId, a.SessionId, a.Session.StartsAt, a.Status })
                .ToListAsync())
            .Select(a => new DashAttendance(a.MemberId, a.GroupId, a.SessionId, LocalDay(a.StartsAt), a.Status == AttendanceStatus.Present))
            .ToList();

        var lastPresent = (await db.Attendance.AsNoTracking()
                .Where(a => a.ClubId == clubId && a.Status == AttendanceStatus.Present && ids.Contains(a.MemberId))
                .GroupBy(a => a.MemberId)
                .Select(g => new { MemberId = g.Key, Last = g.Max(a => a.Session.StartsAt) })
                .ToListAsync())
            .ToDictionary(x => x.MemberId, x => LocalDay(x.Last));

        // money only for those who may see it
        List<DashPayment>? payments = null;
        if (isAdmin && FeeAccess.CanSeeAmounts(roles))
        {
            var firstMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-(ClubDashboardCalculator.RevenueMonths - 1));
            var fromUtc = StartOfDayUtc(firstMonth);
            payments = (await db.Payments.AsNoTracking()
                    .Where(p => p.ClubId == clubId && p.Status == PaymentStatus.Succeeded && p.Currency == "EUR" &&
                                p.PaidAt != null && p.PaidAt >= fromUtc)
                    .Select(p => new { p.PaidAt, p.Amount })
                    .ToListAsync())
                .Select(p => new DashPayment(LocalDay(p.PaidAt!.Value), p.Amount))
                .ToList();
        }

        return Results.Ok(ClubDashboardCalculator.Calculate(today, dashMembers, dashGroups, recent, lastPresent, payments));
    }
}
