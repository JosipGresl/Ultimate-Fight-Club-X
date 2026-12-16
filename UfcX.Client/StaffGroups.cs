namespace UfcX.Client;

public record SportInfo(long Id, string Name, bool IsActive);
public record CreateSportRequest(string Name);
public record CreateGroupRequest(long SportId, string Name);

/// <summary>A member of a group. JoinedOn is the day they joined this group.</summary>
public record GroupMemberInfo(long MemberId, string FullName, DateOnly JoinedOn, DateOnly? LeftOn);

public record TrainerInfo(long UserId, string DisplayName, string Email);

/// <summary>The calls the group management screens make (admin only on the server).</summary>
public static class StaffGroupsApi
{
    public static Task<List<SportInfo>> GetSportsAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<List<SportInfo>>("api/sports", ct);

    public static Task<SportInfo> CreateSportAsync(this ApiClient api, string name, CancellationToken ct = default) =>
        api.PostAsync<SportInfo>("api/sports", new CreateSportRequest(name), ct);

    public static Task<GroupSummary> CreateGroupAsync(this ApiClient api, long sportId, string name, CancellationToken ct = default) =>
        api.PostAsync<GroupSummary>("api/groups", new CreateGroupRequest(sportId, name), ct);

    public static Task<List<GroupMemberInfo>> GetGroupMembersAsync(this ApiClient api, long groupId, CancellationToken ct = default) =>
        api.GetAsync<List<GroupMemberInfo>>($"api/groups/{groupId}/members", ct);

    /// <summary>All trainers of the club (admin only).</summary>
    public static Task<List<TrainerInfo>> GetTrainersAsync(this ApiClient api, CancellationToken ct = default) =>
        api.GetAsync<List<TrainerInfo>>("api/trainers", ct);

    public static Task<List<TrainerInfo>> GetGroupTrainersAsync(this ApiClient api, long groupId, CancellationToken ct = default) =>
        api.GetAsync<List<TrainerInfo>>($"api/groups/{groupId}/trainers", ct);

    /// <summary>Safe to repeat: assigning a trainer who is already there changes nothing.</summary>
    public static Task AddGroupTrainerAsync(this ApiClient api, long groupId, long userId, CancellationToken ct = default) =>
        api.PutAsync($"api/groups/{groupId}/trainers/{userId}", null, ct);

    public static Task RemoveGroupTrainerAsync(this ApiClient api, long groupId, long userId, CancellationToken ct = default) =>
        api.DeleteAsync($"api/groups/{groupId}/trainers/{userId}", ct);
}

/// <summary>Texts and small rules for the group screens (no UI, so they can be tested).</summary>
public static class GroupTexts
{
    public const int MaxNameLength = 100;

    /// <summary>Null when the name of a sport or group is fine.</summary>
    public static string? ValidateName(string? name) =>
        string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength
            ? $"Naziv je obavezan (najviše {MaxNameLength} znakova)."
            : null;

    /// <summary>Active groups first, then by name.</summary>
    public static List<GroupSummary> Sort(IEnumerable<GroupSummary> groups) =>
        groups.OrderByDescending(g => g.IsActive)
              .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
              .ToList();

    public static string Subtitle(GroupSummary group) =>
        group.IsActive ? group.SportName : $"{group.SportName} · neaktivna";

    /// <summary>Those who are in the group now, by name.</summary>
    public static List<GroupMemberInfo> CurrentMembers(IEnumerable<GroupMemberInfo> members) =>
        members.Where(m => m.LeftOn is null)
               .OrderBy(m => m.FullName, StringComparer.OrdinalIgnoreCase)
               .ToList();

    public static string MemberLine(GroupMemberInfo member) => $"u grupi od {ProfileTexts.Date(member.JoinedOn)}";

    public static string TrainerLine(TrainerInfo trainer) =>
        string.IsNullOrWhiteSpace(trainer.DisplayName) ? trainer.Email : $"{trainer.DisplayName} ({trainer.Email})";

    /// <summary>Trainers of the club who are not yet in the group, by name.</summary>
    public static List<TrainerInfo> AvailableTrainers(IEnumerable<TrainerInfo> all, IEnumerable<TrainerInfo> inGroup)
    {
        var taken = inGroup.Select(t => t.UserId).ToHashSet();
        return all.Where(t => !taken.Contains(t.UserId))
                  .OrderBy(t => TrainerLine(t), StringComparer.OrdinalIgnoreCase)
                  .ToList();
    }

    /// <summary>Active members of the club who are not in the group now, by name.</summary>
    public static List<MemberSummary> AvailableMembers(IEnumerable<MemberSummary> all, IEnumerable<GroupMemberInfo> inGroup)
    {
        var taken = CurrentMembers(inGroup).Select(m => m.MemberId).ToHashSet();
        return all.Where(m => m.LeftOn is null && !taken.Contains(m.Id))
                  .OrderBy(m => m.FullName, StringComparer.OrdinalIgnoreCase)
                  .ToList();
    }
}
