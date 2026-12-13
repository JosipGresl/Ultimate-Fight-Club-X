using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;

namespace UfcX.Api.Notifications;

/// <summary>
/// Writes one notice for one person, together with its push and email deliveries.
/// The (recipient, key) pair is unique, so writing the same notice twice does nothing the second time.
/// </summary>
public static class NotificationWriter
{
    /// <summary>Returns true if a new notice was written, false if that one already existed.</summary>
    public static async Task<bool> TryWriteAsync(
        UfcxDbContext db, long clubId, long recipientUserId, long? memberId, string type,
        string title, string body, DateOnly? relatedDate, string dedupeKey, CancellationToken ct)
    {
        // The CAST lets PostgreSQL know the type of a parameter that is null.
        var ids = await db.Database.SqlQuery<long>($"""
            INSERT INTO notifications (club_id, recipient_user_id, member_id, type, title, body, related_date, dedupe_key)
            VALUES ({clubId}, {recipientUserId}, CAST({memberId} AS bigint), {type}, {title}, {body}, CAST({relatedDate} AS date), {dedupeKey})
            ON CONFLICT (recipient_user_id, dedupe_key) DO NOTHING
            RETURNING id AS "Value"
            """).ToListAsync(ct);

        if (ids.Count == 0) return false;

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO notification_deliveries (notification_id, channel) VALUES ({ids[0]}, 'push'), ({ids[0]}, 'email')", ct);
        return true;
    }
}
