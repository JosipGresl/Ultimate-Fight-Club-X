using System.Globalization;

namespace UfcX.Client;

public record SessionSummary(long Id, long GroupId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, long? TrainerUserId);
public record CreateSessionRequest(DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>Status is null while nothing has been recorded for that member yet.</summary>
public record AttendanceRow(long MemberId, string FullName, string? Status);
public record AttendanceEntry(long MemberId, string Status);
public record RecordAttendanceRequest(List<AttendanceEntry> Entries);

/// <summary>The calls the attendance screen makes, as typed methods on top of ApiClient.</summary>
public static class StaffAttendanceApi
{
    /// <summary>Every time is sent as UTC: the server's database accepts only UTC instants.
    /// Sessions of a group; by default the server returns 30 days back and 30 days ahead.</summary>
    public static Task<List<SessionSummary>> GetSessionsAsync(this ApiClient api, long groupId,
        DateTimeOffset? from = null, DateTimeOffset? to = null, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (from is not null) query.Add("from=" + Uri.EscapeDataString(from.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
        if (to is not null) query.Add("to=" + Uri.EscapeDataString(to.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
        var path = $"api/groups/{groupId}/sessions" + (query.Count == 0 ? "" : "?" + string.Join("&", query));
        return api.GetAsync<List<SessionSummary>>(path, ct);
    }

    public static Task<SessionSummary> CreateSessionAsync(this ApiClient api, long groupId,
        DateTimeOffset startsAt, DateTimeOffset endsAt, CancellationToken ct = default) =>
        api.PostAsync<SessionSummary>($"api/groups/{groupId}/sessions", new CreateSessionRequest(startsAt.ToUniversalTime(), endsAt.ToUniversalTime()), ct);

    public static Task<List<AttendanceRow>> GetAttendanceAsync(this ApiClient api, long sessionId, CancellationToken ct = default) =>
        api.GetAsync<List<AttendanceRow>>($"api/sessions/{sessionId}/attendance", ct);

    /// <summary>Saves the statuses; the server answers with the whole list as it is now.</summary>
    public static Task<List<AttendanceRow>> RecordAttendanceAsync(this ApiClient api, long sessionId,
        IEnumerable<AttendanceEntry> entries, CancellationToken ct = default) =>
        api.PutAsync<List<AttendanceRow>>($"api/sessions/{sessionId}/attendance", new RecordAttendanceRequest(entries.ToList()), ct);
}

/// <summary>Texts and small rules for the attendance screen (no UI, so they can be tested).</summary>
public static class AttendanceTexts
{
    public const string Present = "present";
    public const string Absent = "absent";
    public const string Excused = "excused";

    /// <summary>The cycle one tap goes through: not recorded → present → absent → excused → present.</summary>
    public static string NextStatus(string? current) => current switch
    {
        Present => Absent,
        Absent => Excused,
        _ => Present
    };

    public static string Label(string? status) => status switch
    {
        Present => "Prisutan",
        Absent => "Odsutan",
        Excused => "Opravdano",
        _ => "Nije označeno"
    };

    /// <summary>"pon 15.12.2026. 18:00–19:30" in the given time zone.</summary>
    public static string Describe(SessionSummary session, TimeZoneInfo zone)
    {
        var start = TimeZoneInfo.ConvertTime(session.StartsAt, zone);
        var end = TimeZoneInfo.ConvertTime(session.EndsAt, zone);
        var day = start.DayOfWeek switch
        {
            DayOfWeek.Monday => "pon",
            DayOfWeek.Tuesday => "uto",
            DayOfWeek.Wednesday => "sri",
            DayOfWeek.Thursday => "čet",
            DayOfWeek.Friday => "pet",
            DayOfWeek.Saturday => "sub",
            _ => "ned"
        };
        return $"{day} {start:dd.MM.yyyy.} {start:HH:mm}–{end:HH:mm}";
    }

    /// <summary>"Prisutno: 5 · Odsutno: 1 · Opravdano: 0 · Neoznačeno: 2".</summary>
    public static string Summary(IEnumerable<string?> statuses)
    {
        var list = statuses.ToList();
        int Count(string s) => list.Count(x => x == s);
        return $"Prisutno: {Count(Present)} · Odsutno: {Count(Absent)} · Opravdano: {Count(Excused)} · Neoznačeno: {list.Count(x => x is null)}";
    }

    /// <summary>The entries to send: only members who have been marked. Null error means the list is fine.</summary>
    public static (List<AttendanceEntry> Entries, string? Error) BuildEntries(IEnumerable<(long MemberId, string? Status)> rows)
    {
        var entries = rows.Where(r => r.Status is not null)
            .Select(r => new AttendanceEntry(r.MemberId, r.Status!)).ToList();
        if (entries.Count == 0) return (entries, "Označi barem jednog člana.");
        if (entries.Count > 500) return (entries, "Najviše 500 članova odjednom.");
        return (entries, null);
    }

    /// <summary>Start and end of a new session on a given day, in the given zone (length in minutes, 1 to 360).</summary>
    public static (DateTimeOffset Start, DateTimeOffset End, string? Error) NewSession(
        DateOnly day, TimeSpan startTime, int minutes, TimeZoneInfo zone)
    {
        if (minutes is < 1 or > 360)
            return (default, default, "Trening mora trajati od 1 minute do 6 sati.");
        var local = day.ToDateTime(TimeOnly.FromTimeSpan(startTime), DateTimeKind.Unspecified);
        var start = new DateTimeOffset(local, zone.GetUtcOffset(local));
        return (start, start.AddMinutes(minutes), null);
    }

    /// <summary>The session to open first: the one that starts closest to now (earlier one wins a tie).</summary>
    public static SessionSummary? PickDefault(IEnumerable<SessionSummary> sessions, DateTimeOffset now) =>
        sessions.OrderBy(s => (s.StartsAt - now).Duration()).ThenBy(s => s.StartsAt).FirstOrDefault();
}
