using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class GroupMemberRow
{
    public long MemberId { get; init; }
    public string Name { get; init; } = "";
    public string Detail { get; init; } = "";
}

public class GroupTrainerRow
{
    public long UserId { get; init; }
    public string Text { get; init; } = "";
}

/// <summary>One group: its members and its trainers, which an admin can change.</summary>
public partial class ApiGroupDetailViewModel(ApiClient api) : ObservableObject, IQueryAttributable
{
    private long _groupId;
    private GroupSummary? _group;
    private List<GroupMemberInfo> _members = [];
    private List<TrainerInfo> _trainers = [];

    public ObservableCollection<GroupMemberRow> Members { get; } = new();
    public ObservableCollection<GroupTrainerRow> Trainers { get; } = new();

    [ObservableProperty] private string groupName = "";
    [ObservableProperty] private string sportName = "";
    [ObservableProperty] private string toggleActiveText = "Deaktiviraj grupu";
    [ObservableProperty] private bool noMembers;
    [ObservableProperty] private bool noTrainers;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("groupId", out var value))
        {
            _groupId = Convert.ToInt64(value);
            _ = LoadAsync();
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        await ReloadAsync();
    }

    /// <summary>Reads the screen again without wiping an error that an action has just set.</summary>
    private async Task ReloadAsync()
    {
        if (_groupId == 0) return;

        IsRefreshing = true;
        try
        {
            var group = (await api.GetGroupsAsync()).FirstOrDefault(g => g.Id == _groupId);
            if (group is null) { ErrorMessage = "Grupa ne postoji."; return; }
            _group = group;
            GroupName = group.Name;
            SportName = GroupTexts.Subtitle(group);
            ToggleActiveText = GroupChangeTexts.ToggleGroupText(group.IsActive);

            _members = await api.GetGroupMembersAsync(_groupId);
            _trainers = await api.GetGroupTrainersAsync(_groupId);

            Members.Clear();
            foreach (var m in GroupTexts.CurrentMembers(_members))
                Members.Add(new GroupMemberRow { MemberId = m.MemberId, Name = m.FullName, Detail = GroupTexts.MemberLine(m) });
            NoMembers = Members.Count == 0;

            Trainers.Clear();
            foreach (var t in _trainers.OrderBy(GroupTexts.TrainerLine, StringComparer.OrdinalIgnoreCase))
                Trainers.Add(new GroupTrainerRow { UserId = t.UserId, Text = GroupTexts.TrainerLine(t) });
            NoTrainers = Trainers.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    [RelayCommand]
    private async Task RenameGroupAsync()
    {
        var group = _group;
        if (group is null) return;

        var name = await Shell.Current.DisplayPromptAsync(
            "Preimenuj grupu", "Naziv grupe", "Spremi", "Odustani", initialValue: group.Name, maxLength: GroupTexts.MaxNameLength);
        if (name is null) return;   // cancelled

        var error = GroupTexts.ValidateName(name);
        if (error is not null) { ErrorMessage = error; return; }

        await RunAsync(() => api.UpdateGroupAsync(group.Id, name.Trim(), group.IsActive));
    }

    /// <summary>Switches the group off (no new trainings or members; what it has stays) or on again.</summary>
    [RelayCommand]
    private async Task ToggleActiveAsync()
    {
        var group = _group;
        if (group is null) return;

        if (group.IsActive &&
            !await Shell.Current.DisplayAlert("Deaktivacija grupe", GroupChangeTexts.DeactivateGroupConfirm(group.Name), "Deaktiviraj", "Odustani"))
            return;

        await RunAsync(() => api.UpdateGroupAsync(group.Id, group.Name, !group.IsActive));
    }

    [RelayCommand]
    private async Task AddMemberAsync()
    {
        ErrorMessage = "";
        List<MemberSummary> all;
        try { all = await api.GetMembersAsync(includeLeft: false); }
        catch (ApiException ex) { ErrorMessage = ex.Message; return; }

        var choices = GroupTexts.AvailableMembers(all, _members);
        if (choices.Count == 0) { ErrorMessage = "Nema člana kojeg se može dodati u ovu grupu."; return; }

        var labels = choices.Select(m => m.FullName).ToArray();
        var picked = await Shell.Current.DisplayActionSheet("Dodaj člana u grupu", "Odustani", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return;

        await RunAsync(() => api.JoinGroupAsync(_groupId, choices[index].Id));
    }

    [RelayCommand]
    private async Task RemoveMemberAsync(GroupMemberRow? row)
    {
        if (row is null) return;
        var confirm = await Shell.Current.DisplayAlert("Izlazak iz grupe", $"Maknuti {row.Name} iz grupe {GroupName}?", "Da", "Odustani");
        if (!confirm) return;

        await RunAsync(() => api.LeaveGroupAsync(_groupId, row.MemberId));
    }

    [RelayCommand]
    private async Task AddTrainerAsync()
    {
        ErrorMessage = "";
        List<TrainerInfo> all;
        try { all = await api.GetTrainersAsync(); }
        catch (ApiException ex) { ErrorMessage = ex.Message; return; }

        var choices = GroupTexts.AvailableTrainers(all, _trainers);
        if (choices.Count == 0) { ErrorMessage = "Nema trenera kojeg se može dodati."; return; }

        var labels = choices.Select(GroupTexts.TrainerLine).ToArray();
        var picked = await Shell.Current.DisplayActionSheet("Dodaj trenera", "Odustani", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return;

        await RunAsync(() => api.AddGroupTrainerAsync(_groupId, choices[index].UserId));
    }

    [RelayCommand]
    private async Task RemoveTrainerAsync(GroupTrainerRow? row)
    {
        if (row is null) return;
        var confirm = await Shell.Current.DisplayAlert("Makni trenera", $"Maknuti trenera {row.Text} iz grupe {GroupName}? Više neće moći voditi ovu grupu.", "Da", "Odustani");
        if (!confirm) return;

        await RunAsync(() => api.RemoveGroupTrainerAsync(_groupId, row.UserId));
    }

    /// <summary>Runs a change, shows what the server says if it refuses, and reloads the screen.</summary>
    private async Task RunAsync(Func<Task> change)
    {
        ErrorMessage = "";
        try { await change(); }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
        await ReloadAsync();
    }
}
