using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;

namespace UfcX.Api;

/// <summary>Today's date as the club sees it (its own time zone), not as UTC sees it.</summary>
public static class ClubClock
{
    /// <summary>The club's time zone (UTC when none is set or the name is unknown).</summary>
    public static async Task<TimeZoneInfo> ZoneAsync(UfcxDbContext db, long clubId)
    {
        var timezone = await db.ClubSettings.Where(s => s.ClubId == clubId)
            .Select(s => s.Timezone).FirstOrDefaultAsync();
        try { return timezone is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timezone); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.Utc; }
    }

    public static async Task<DateOnly> TodayAsync(UfcxDbContext db, long clubId, TimeProvider time)
    {
        var timezone = await db.ClubSettings.Where(s => s.ClubId == clubId)
            .Select(s => s.Timezone).FirstOrDefaultAsync();
        var now = time.GetUtcNow();
        try
        {
            var zone = timezone is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timezone);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(now.UtcDateTime);
        }
    }
}
