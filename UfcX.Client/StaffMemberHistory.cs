namespace UfcX.Client;

/// <summary>One recorded training of a member: when, in which group, and whether they came.</summary>
public record MemberAttendanceItem(long SessionId, long GroupId, DateTimeOffset StartsAt, string Status);

/// <summary>Bringing a former member back, and a member's attendance history.</summary>
public static class StaffMemberHistoryApi
{
    /// <summary>Clears the end date of a former member (admin only). The join date stays and the groups are not restored.</summary>
    public static Task<MemberDetail> RejoinMemberAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.PostAsync<MemberDetail>($"api/members/{memberId}/rejoin", null, ct);

    /// <summary>The newest recorded trainings of the member (the server sends at most 200).</summary>
    public static Task<List<MemberAttendanceItem>> GetMemberAttendanceAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.GetAsync<List<MemberAttendanceItem>>($"api/members/{memberId}/attendance", ct);
}

/// <summary>Texts for the member history screens (no UI, so they can be tested).</summary>
public static class MemberHistoryTexts
{
    /// <summary>The server returns at most this many entries, newest first.</summary>
    public const int MaxItems = 200;

    /// <summary>Only an admin brings a member back, and only a member who has left.</summary>
    public static bool CanRejoin(bool isAdmin, DateOnly? leftOn) => isAdmin && leftOn is not null;

    public static string RejoinConfirm(string fullName) =>
        $"Vratiti {fullName} u klub? Datum učlanjenja ostaje isti. Grupe iz kojih je otišao treba ponovno dodati, " +
        "a članarinu izdati na kartici Članarine.";

    private static string DayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "pon",
        DayOfWeek.Tuesday => "uto",
        DayOfWeek.Wednesday => "sri",
        DayOfWeek.Thursday => "čet",
        DayOfWeek.Friday => "pet",
        DayOfWeek.Saturday => "sub",
        _ => "ned"
    };

    /// <summary>"pon 15.12.2026. 18:00" in the given time zone.</summary>
    public static string When(DateTimeOffset startsAt, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(startsAt, zone);
        return $"{DayName(local.DayOfWeek)} {local:dd.MM.yyyy.} {local:HH:mm}";
    }

    /// <summary>The group's name, or a plain word when the member is no longer in a group that the account may see.</summary>
    public static string GroupName(long groupId, IReadOnlyDictionary<long, string> names) =>
        names.TryGetValue(groupId, out var name) ? name : "Druga grupa";

    public static Tone StatusTone(string status) => status switch
    {
        AttendanceTexts.Present => Tone.Good,
        AttendanceTexts.Absent => Tone.Bad,
        AttendanceTexts.Excused => Tone.Warning,
        _ => Tone.Neutral
    };

    /// <summary>"Prisutan: 12 · Odsutan: 3 · Opravdano: 1". Nothing recorded gives a short sentence instead.</summary>
    public static string Summary(IReadOnlyCollection<MemberAttendanceItem> items)
    {
        if (items.Count == 0) return "Još nema evidentiranih dolazaka.";
        int Count(string status) => items.Count(i => i.Status == status);
        var text = $"Prisutan: {Count(AttendanceTexts.Present)} · Odsutan: {Count(AttendanceTexts.Absent)} · Opravdano: {Count(AttendanceTexts.Excused)}";
        return items.Count >= MaxItems ? text + $" (zadnjih {MaxItems} termina)" : text;
    }
}
