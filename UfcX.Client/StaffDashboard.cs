namespace UfcX.Client;

public record RevenueMonth(DateOnly Month, decimal Amount);
public record GroupActivity(long GroupId, string Name, int MembersCount, int Sessions, double AveragePresent);
public record InactiveMember(long MemberId, string FullName, string Groups, DateOnly? LastSeen);

/// <summary>Revenue figures are null for a trainer.</summary>
public record DashboardSummary(
    int ActiveMembers, int NewThisMonth, int FeesOverdue, int FeesNoPayment,
    decimal? RevenueThisMonth, string Currency, List<RevenueMonth>? RevenueByMonth,
    List<GroupActivity> Groups, List<InactiveMember> Inactive);

/// <summary>One horizontal bar: a label, the value as text, and how full it is (0 to 1).</summary>
public record BarInfo(string Label, string Value, double Progress);

public static class StaffDashboardApi
{
    public static Task<DashboardSummary> GetDashboardAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<DashboardSummary>("api/dashboard", ct);
}

/// <summary>Texts and bars for the overview screen (no UI, so they can be tested).</summary>
public static class DashboardTexts
{
    public static string MonthLabel(DateOnly month) => month.ToString("MM.yyyy.", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"1 član", "2 člana", "5 članova", "11 članova", "21 član".</summary>
    public static string Members(int count) => count % 10 == 1 && count % 100 != 11 ? $"{count} član"
        : count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14 ? $"{count} člana"
        : $"{count} članova";

    /// <summary>"1 trening", "2 treninga", "5 treninga".</summary>
    public static string Sessions(int count) => count % 10 == 1 && count % 100 != 11 ? $"{count} trening" : $"{count} treninga";

    public static List<BarInfo> RevenueBars(IEnumerable<RevenueMonth> months, string currency)
    {
        var list = months.ToList();
        var max = Math.Max(list.Select(m => m.Amount).DefaultIfEmpty(0).Max(), 1m);
        return list.Select(m => new BarInfo(MonthLabel(m.Month), ProfileTexts.Money(m.Amount, currency), (double)(m.Amount / max))).ToList();
    }

    public static List<BarInfo> GroupBars(IEnumerable<GroupActivity> groups)
    {
        var list = groups.ToList();
        var max = Math.Max(list.Select(g => g.AveragePresent).DefaultIfEmpty(0).Max(), 1d);
        return list.Select(g => new BarInfo(
            $"{g.Name} ({Members(g.MembersCount)})",
            g.Sessions == 0
                ? "nema podataka"
                : $"{g.AveragePresent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',')} po treningu ({Sessions(g.Sessions)})",
            g.AveragePresent / max)).ToList();
    }

    public static string InactiveLine(InactiveMember member) =>
        member.LastSeen is { } seen ? $"zadnji dolazak {ProfileTexts.Date(seen)}" : "nema evidentiranih dolazaka";

    /// <summary>The number on the "fees late" tile: late plus never paid.</summary>
    public static int FeeProblems(DashboardSummary s) => s.FeesOverdue + s.FeesNoPayment;
}
