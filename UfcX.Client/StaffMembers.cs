using System.Globalization;

namespace UfcX.Client;

public record MemberSummary(long Id, string FullName, DateOnly? DateOfBirth, DateOnly JoinedOn, DateOnly? LeftOn, string? MembershipCategory);

/// <summary>Oib is filled in only for an admin; everyone else gets null.</summary>
public record MemberDetail(long Id, string FullName, DateOnly? DateOfBirth, DateOnly JoinedOn, DateOnly? LeftOn,
    string? MembershipCategory, string? Oib, bool IsAnonymized = false);

public record SaveMemberRequest(string FullName, DateOnly DateOfBirth, string? Oib, DateOnly? JoinedOn, string? MembershipCategory);
public record LeaveRequest(DateOnly? LeftOn);

public record GroupSummary(long Id, string Name, long SportId, string SportName, bool IsActive);
public record MemberGroupInfo(long GroupId, string GroupName, string SportName, DateOnly JoinedOn, DateOnly? LeftOn);
public record JoinGroupRequest(long MemberId, DateOnly? JoinedOn);
public record LeaveGroupRequest(DateOnly? LeftOn);

/// <summary>The calls the staff screens for members make, as typed methods on top of ApiClient.</summary>
public static class StaffMembersApi
{
    public static Task<List<MemberSummary>> GetMembersAsync(this ApiClient api, bool includeLeft = true, CancellationToken ct = default) =>
        api.GetAsync<List<MemberSummary>>(includeLeft ? "api/members?includeLeft=true" : "api/members", ct);

    public static Task<MemberDetail> GetMemberAsync(this ApiClient api, long id, CancellationToken ct = default) =>
        api.GetAsync<MemberDetail>($"api/members/{id}", ct);

    public static Task<MemberDetail> CreateMemberAsync(this ApiClient api, SaveMemberRequest request, CancellationToken ct = default) =>
        api.PostAsync<MemberDetail>("api/members", request, ct);

    public static Task<MemberDetail> UpdateMemberAsync(this ApiClient api, long id, SaveMemberRequest request, CancellationToken ct = default) =>
        api.PutAsync<MemberDetail>($"api/members/{id}", request, ct);

    /// <summary>The member leaves the club (today, unless a date is given). Their history stays.</summary>
    public static Task EndMembershipAsync(this ApiClient api, long id, DateOnly? leftOn = null, CancellationToken ct = default) =>
        api.PostAsync($"api/members/{id}/leave", new LeaveRequest(leftOn), ct);

    /// <summary>Removes the personal data of a former member for good (admin only).</summary>
    public static Task AnonymizeMemberAsync(this ApiClient api, long id, CancellationToken ct = default) =>
        api.PostAsync($"api/members/{id}/anonymize", null, ct);

    public static Task<List<GroupSummary>> GetGroupsAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<List<GroupSummary>>("api/groups", ct);

    public static Task<List<MemberGroupInfo>> GetMemberGroupsAsync(this ApiClient api, long memberId, CancellationToken ct = default) =>
        api.GetAsync<List<MemberGroupInfo>>($"api/members/{memberId}/groups", ct);

    public static Task JoinGroupAsync(this ApiClient api, long groupId, long memberId, CancellationToken ct = default) =>
        api.PostAsync($"api/groups/{groupId}/members", new JoinGroupRequest(memberId, null), ct);

    public static Task LeaveGroupAsync(this ApiClient api, long groupId, long memberId, CancellationToken ct = default) =>
        api.PostAsync($"api/groups/{groupId}/members/{memberId}/leave", new LeaveGroupRequest(null), ct);
}

public static class MemberCategories
{
    public static readonly IReadOnlyList<string> All = ["Redovni član", "Mlađi član", "Počasni član"];

    /// <summary>The choices for a member who may already have a category that is not on the list, so it is not lost.</summary>
    public static IReadOnlyList<string> Including(string? current) =>
        string.IsNullOrWhiteSpace(current) || All.Contains(current) ? All : [.. All, current];
}

/// <summary>The lines and checks of the staff screens for members, kept here so they can be tested.</summary>
public static class MemberRules
{
    public static int? Age(DateOnly? dateOfBirth, DateOnly today)
    {
        if (dateOfBirth is not { } dob) return null;
        var age = today.Year - dob.Year;
        if (dob.AddYears(age) > today) age--;
        return age < 0 ? null : age;
    }

    /// <summary>The second line of a row in the list: category and age, or that the member has left.</summary>
    public static string Subtitle(MemberSummary m, DateOnly today)
    {
        if (m.LeftOn is { } left) return $"Bivši član (do {ProfileTexts.Date(left)})";

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.MembershipCategory)) parts.Add(m.MembershipCategory.Trim());
        if (Age(m.DateOfBirth, today) is { } age) parts.Add($"{age} god.");
        return string.Join(" · ", parts);
    }

    public static string Standing(DateOnly joinedOn, DateOnly? leftOn) =>
        leftOn is { } left
            ? $"Bivši član: od {ProfileTexts.Date(joinedOn)} do {ProfileTexts.Date(left)}"
            : $"Aktivan član od {ProfileTexts.Date(joinedOn)}";

    /// <summary>Seven dots and the last four digits; nothing if there is no valid OIB to show.</summary>
    public static string MaskOib(string? oib) =>
        oib is { Length: 11 } ? new string('•', 7) + oib[7..] : "—";

    /// <summary>Those who match the search; former members only when asked for. Active members come first, the order is otherwise kept.</summary>
    public static List<MemberSummary> Filter(IEnumerable<MemberSummary> all, string? query, bool showFormer)
    {
        var text = query?.Trim() ?? "";
        return all
            .Where(m => showFormer || m.LeftOn is null)
            .Where(m => text.Length == 0 || m.FullName.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.LeftOn is not null)
            .ToList();
    }

    /// <summary>The first thing wrong with the form, or null. The server checks everything again.</summary>
    public static string? ValidateForm(string? fullName, DateOnly dateOfBirth, DateOnly joinedOn, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return "Unesi ime i prezime.";
        if (dateOfBirth >= today) return "Datum rođenja mora biti u prošlosti.";
        if (joinedOn < dateOfBirth) return "Datum pristupanja ne može biti prije datuma rođenja.";
        return null;
    }

    /// <summary>Only an admin, only for someone who has left, and only once.</summary>
    public static bool CanAnonymize(bool isAdmin, MemberDetail member) => isAdmin && member.LeftOn is not null && !member.IsAnonymized;

    public static string AnonymizeWarning(string fullName) =>
        $"Trajno obrisati osobne podatke člana {fullName}? Brišu se ime, OIB, datum rođenja, svi skenovi, pregledi, suglasnosti i " +
        "njegovi računi u aplikaciji. Uplate i dolasci ostaju bez imena. Ovo se NE MOŽE vratiti.";

    /// <summary>The admin types the name, so the wrong member is not erased by a quick tap.</summary>
    public static bool ConfirmsName(string? typed, string fullName) =>
        string.Equals(typed?.Trim(), fullName.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>All messages of a refused form, one per line; falls back to the general message.</summary>
    public static string Describe(ApiException ex)
    {
        var lines = ex.FieldErrors.Values.SelectMany(v => v).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
        return lines.Count > 0 ? string.Join("\n", lines) : ex.Message;
    }
}
