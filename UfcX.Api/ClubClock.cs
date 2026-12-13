using Microsoft.EntityFrameworkCore;
using UfcX.Api.Data;

namespace UfcX.Api;

/// <summary>Today's date as the club sees it (its own time zone), not as UTC sees it.</summary>
public static class ClubClock
{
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
