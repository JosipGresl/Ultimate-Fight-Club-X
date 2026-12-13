using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;
using UfcX.Api.Domain;
using UfcX.Core.Reminders;

namespace UfcX.Api.Reminders;

public record ReminderRunResult(int Created, int AlreadyExisting);

/// <summary>
/// Looks for memberships and medical exams that are running out (or just ran out) and writes a notice for
/// the member's own accounts and for the trainers of the member's groups. Running it again changes nothing:
/// every notice has a key (what expires + which reminder), and a notice that already exists is skipped.
/// </summary>
public class ReminderService(UfcxDbContext db, TimeProvider time)
{
    private sealed record Event(long MemberId, string MemberName, string Type, string Key,
        string Title, string Body, DateOnly RelatedDate);

    public async Task<ReminderRunResult> RunAsync(long clubId, CancellationToken ct)
    {
        var today = await ClubClock.TodayAsync(db, clubId, time);
        var settings = await db.ClubSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ClubId == clubId, ct);
        int[] membershipDays = settings?.MembershipReminderDays.Select(d => (int)d).ToArray() ?? [7, 1];
        int[] medicalDays = settings?.MedicalReminderDays.Select(d => (int)d).ToArray() ?? [30, 7];

        var members = await db.Members.AsNoTracking()
            .Where(m => m.ClubId == clubId && m.LeftOn == null && m.AnonymizedAt == null)
            .Select(m => new { m.Id, m.FullName })
            .ToListAsync(ct);

        // Only the newest paid period and the newest exam of a member matter: a renewal replaces the old one.
        var periods = (await db.MembershipPeriods.AsNoTracking()
                .Where(p => p.ClubId == clubId && p.Status == PeriodStatus.Paid)
                .Select(p => new { p.Id, p.MemberId, p.ValidUntil }).ToListAsync(ct))
            .GroupBy(p => p.MemberId).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.ValidUntil).First());
        var exams = (await db.Set<MedicalExam>().AsNoTracking()
                .Where(e => e.ClubId == clubId)
                .Select(e => new { e.Id, e.MemberId, e.ValidUntil }).ToListAsync(ct))
            .GroupBy(e => e.MemberId).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.ValidUntil).First());

        // Who is told: the accounts linked to the member, and the trainers of the member's groups.
        var activeUsers = (await db.AppUsers.AsNoTracking().Where(u => u.IsActive).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var links = await db.MemberUserLinks.AsNoTracking().Where(l => l.ClubId == clubId)
            .Select(l => new { l.MemberId, l.UserId }).ToListAsync(ct);
        var trainers = await (
                from gm in db.GroupMemberships
                where gm.ClubId == clubId && (gm.LeftOn == null || gm.LeftOn >= today)
                join t in db.GroupTrainers on gm.GroupId equals t.GroupId
                where t.ClubId == clubId
                select new { gm.MemberId, t.UserId })
            .Distinct().ToListAsync(ct);
        var recipients = links.Concat(trainers).GroupBy(r => r.MemberId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.UserId).Where(activeUsers.Contains).Distinct().ToList());

        var events = new List<Event>();
        foreach (var m in members)
        {
            if (periods.TryGetValue(m.Id, out var p))
            {
                var d = ReminderPlanner.Decide(today, p.ValidUntil, membershipDays);
                var daysLeft = p.ValidUntil.DayNumber - today.DayNumber;
                if (d.Kind != ReminderKind.None)
                {
                    var (title, body) = ReminderTexts.Build(ReminderSubject.Membership, d.Kind, m.FullName, p.ValidUntil, daysLeft);
                    events.Add(d.Kind == ReminderKind.Expiring
                        ? new Event(m.Id, m.FullName, NotificationTypes.MembershipExpiring, NotificationKeys.MembershipExpiring(p.Id, d.DaysBefore), title, body, p.ValidUntil)
                        : new Event(m.Id, m.FullName, NotificationTypes.MembershipExpired, NotificationKeys.MembershipExpired(p.Id), title, body, p.ValidUntil));
                }
            }

            if (exams.TryGetValue(m.Id, out var e))
            {
                var d = ReminderPlanner.Decide(today, e.ValidUntil, medicalDays);
                var daysLeft = e.ValidUntil.DayNumber - today.DayNumber;
                if (d.Kind != ReminderKind.None)
                {
                    var (title, body) = ReminderTexts.Build(ReminderSubject.MedicalExam, d.Kind, m.FullName, e.ValidUntil, daysLeft);
                    events.Add(d.Kind == ReminderKind.Expiring
                        ? new Event(m.Id, m.FullName, NotificationTypes.MedicalExpiring, NotificationKeys.MedicalExpiring(e.Id, d.DaysBefore), title, body, e.ValidUntil)
                        : new Event(m.Id, m.FullName, NotificationTypes.MedicalExpired, NotificationKeys.MedicalExpired(e.Id), title, body, e.ValidUntil));
                }
            }
        }

        var created = 0;
        var existing = 0;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        foreach (var ev in events)
        {
            if (!recipients.TryGetValue(ev.MemberId, out var users)) continue;
            foreach (var userId in users)
            {
                // ON CONFLICT DO NOTHING makes this safe to repeat and safe if two runs overlap.
                var ids = await db.Database.SqlQuery<long>($"""
                    INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, related_date, dedupe_key)
                    VALUES ({clubId}, {userId}, {ev.MemberId}, {ev.Type}, {ev.Title}, {ev.Body}, {ev.RelatedDate}, {ev.Key})
                    ON CONFLICT (recipient_user_id, dedupe_key) DO NOTHING
                    RETURNING id AS "Value"
                    """).ToListAsync(ct);

                if (ids.Count == 0) { existing++; continue; }

                // One delivery row per channel; a sender later picks them up.
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO notification_deliveries (notification_id, channel) VALUES ({ids[0]}, 'push'), ({ids[0]}, 'email')", ct);
                created++;
            }
        }

        await tx.CommitAsync(ct);
        return new ReminderRunResult(created, existing);
    }
}
