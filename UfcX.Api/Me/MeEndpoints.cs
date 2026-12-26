using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using UfcX.Api.Auth;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Api.Members;
using UfcX.Core.Auth;
using UfcX.Core.Competitions;
using UfcX.Core.Documents;
using UfcX.Core.Fees;

namespace UfcX.Api.Me;

/// <summary>
/// The person's own screen in one call: who they are, how many notices are unread, and for each member they
/// are linked to (themselves, or a child) the membership, the medical exam and the consent.
/// </summary>
public static class MeEndpoints
{
    public static void MapMeEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/me/overview", Get).RequireAuthorization();

    private static async Task<IResult> Get(UfcxDbContext db, ClaimsPrincipal user, TimeProvider time, CancellationToken ct)
    {
        var clubId = user.GetClubId();
        var userId = user.GetUserId();
        var today = await ClubClock.TodayAsync(db, clubId, time);

        var displayName = await db.AppUsers.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) ?? "";
        var unread = await db.Notifications.CountAsync(n => n.ClubId == clubId && n.RecipientUserId == userId && n.ReadAt == null, ct);

        var settings = await db.ClubSettings.AsNoTracking().Where(s => s.ClubId == clubId)
            .Select(s => new { s.MembershipReminderDays, s.MedicalReminderDays }).FirstOrDefaultAsync(ct);
        var membershipWarn = settings?.MembershipReminderDays.Select(d => (int)d).DefaultIfEmpty(7).Max() ?? 7;
        var medicalWarn = settings?.MedicalReminderDays.Select(d => (int)d).DefaultIfEmpty(30).Max() ?? 30;

        // Only members this account is linked to: even an admin sees their own children here, not the whole club.
        var people = await (
                from l in MemberLinks.Active(db, clubId).AsNoTracking()
                where l.UserId == userId
                join m in db.Members.AsNoTracking() on l.MemberId equals m.Id
                where m.LeftOn == null && m.AnonymizedAt == null
                orderby m.FullName
                select new { m.Id, m.FullName, m.DateOfBirth, l.AccessAs })
            .ToListAsync(ct);
        var ids = people.Select(p => p.Id).ToList();

        var periods = await db.MembershipPeriods.AsNoTracking()
            .Where(p => p.ClubId == clubId && ids.Contains(p.MemberId) && p.Status != PeriodStatus.Cancelled)
            .Select(p => new { p.MemberId, p.Status, p.ValidFrom, p.ValidUntil, p.AmountDue, p.Currency })
            .ToListAsync(ct);
        var exams = await db.Set<MedicalExam>().AsNoTracking()
            .Where(e => e.ClubId == clubId && ids.Contains(e.MemberId))
            .GroupBy(e => e.MemberId).Select(g => new { MemberId = g.Key, ValidUntil = g.Max(e => e.ValidUntil) })
            .ToListAsync(ct);
        var consents = await db.Set<MemberConsent>().AsNoTracking()
            .Where(c => c.ClubId == clubId && ids.Contains(c.MemberId) && c.RevokedOn == null)
            .Select(c => new { c.MemberId, c.Kind })
            .ToListAsync(ct);
        var groups = await db.GroupMemberships.AsNoTracking()
            .Where(gm => gm.ClubId == clubId && ids.Contains(gm.MemberId) && gm.JoinedOn <= today && (gm.LeftOn == null || gm.LeftOn >= today))
            .Select(gm => new { gm.MemberId, gm.Group.Name })
            .ToListAsync(ct);

        var members = new List<MeMember>();
        foreach (var p in people)
        {
            var mine = periods.Where(x => x.MemberId == p.Id).ToList();
            DateOnly? paidUntil = mine.Where(x => x.Status == PeriodStatus.Paid).Select(x => (DateOnly?)x.ValidUntil).Max();
            var pending = mine.Where(x => x.Status == PeriodStatus.Pending).OrderByDescending(x => x.ValidFrom).FirstOrDefault();
            var membershipStanding = PeriodRules.Standing(today, paidUntil, membershipWarn);

            DateOnly? examUntil = exams.Where(x => x.MemberId == p.Id).Select(x => (DateOnly?)x.ValidUntil).FirstOrDefault();
            var medicalStanding = MedicalExamRules.Standing(today, examUntil, medicalWarn);

            var isMinor = p.DateOfBirth is { } dob && AgeRules.IsMinor(dob, today);
            var requiredKind = ConsentRules.RequiredKind(isMinor);
            var consentPresent = consents.Any(c => c.MemberId == p.Id && c.Kind == requiredKind);

            members.Add(new MeMember(
                p.Id, p.FullName, p.AccessAs,
                groups.Where(g => g.MemberId == p.Id).Select(g => g.Name).OrderBy(n => n).ToList(),
                // It is their own member, so they see what is due.
                new MeMembership(membershipStanding.ToString(), paidUntil, PeriodRules.DaysLeft(today, paidUntil), pending?.AmountDue, pending?.Currency),
                new MeMedical(medicalStanding.ToString(), examUntil, examUntil is { } v ? v.DayNumber - today.DayNumber : null),
                new MeConsent(requiredKind, consentPresent),
                AttentionRules.For(membershipStanding, medicalStanding, consentPresent).Select(a => a.ToString()).ToList()));
        }

        return Results.Ok(new OverviewResponse(userId, displayName, user.GetRoles(), unread, members));
    }
}
