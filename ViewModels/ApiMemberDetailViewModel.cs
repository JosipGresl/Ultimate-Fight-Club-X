using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public class MemberGroupItem
{
    public long GroupId { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool IsOpen { get; init; }
    /// <summary>Only an admin takes a member out of a group, and only from a group they are still in.</summary>
    public bool CanLeave { get; init; }
}

/// <summary>One member, with the groups they are in. Admins can edit, end the membership and change groups.</summary>
public partial class ApiMemberDetailViewModel(ApiClient api, UserContext user) : ObservableObject, IQueryAttributable
{
    private long _memberId;

    public ObservableCollection<MemberGroupItem> Groups { get; } = new();

    [ObservableProperty] private string fullName = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private Color statusColor = Colors.Gray;
    [ObservableProperty] private string categoryText = "";
    [ObservableProperty] private string dateOfBirthText = "";
    [ObservableProperty] private string oibText = "";
    [ObservableProperty] private bool noGroups;
    [ObservableProperty] private bool canEdit;
    [ObservableProperty] private bool canEnd;
    [ObservableProperty] private bool canAddToGroup;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;

    private List<MemberGroupInfo> _groups = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("memberId", out var value))
        {
            _memberId = Convert.ToInt64(value);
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
        if (_memberId == 0) return;

        IsRefreshing = true;
        try
        {
            var member = await api.GetMemberAsync(_memberId);
            _groups = await api.GetMemberGroupsAsync(_memberId);

            FullName = member.FullName;
            CategoryText = string.IsNullOrWhiteSpace(member.MembershipCategory) ? "—" : member.MembershipCategory;
            DateOfBirthText = member.DateOfBirth is { } dob ? ProfileTexts.Date(dob) : "—";
            OibText = MemberRules.MaskOib(member.Oib);
            StatusText = MemberRules.Standing(member.JoinedOn, member.LeftOn);
            StatusColor = member.LeftOn is null ? ToneColors.For(Tone.Good) : ToneColors.For(Tone.Neutral);

            var active = member.LeftOn is null;
            CanEdit = user.IsAdmin;
            CanEnd = user.IsAdmin && active;
            CanAddToGroup = user.IsAdmin && active;

            Groups.Clear();
            foreach (var g in _groups)
            {
                var open = g.LeftOn is null;
                Groups.Add(new MemberGroupItem
                {
                    GroupId = g.GroupId,
                    Title = g.GroupName,
                    Detail = open
                        ? $"{g.SportName} · od {ProfileTexts.Date(g.JoinedOn)}"
                        : $"{g.SportName} · {ProfileTexts.Date(g.JoinedOn)} – {ProfileTexts.Date(g.LeftOn!.Value)}",
                    IsOpen = open,
                    CanLeave = user.IsAdmin && open
                });
            }
            NoGroups = Groups.Count == 0;
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private Task EditAsync() => Shell.Current.GoToAsync($"apimemberform?memberId={_memberId}");

    [RelayCommand]
    private Task OpenDocumentsAsync() => Shell.Current.GoToAsync($"apimemberdocuments?memberId={_memberId}");

    [RelayCommand]
    private async Task EndMembershipAsync()
    {
        var confirm = await Shell.Current.DisplayAlert(
            "Završi članstvo",
            $"Označiti da {FullName} više nije član? Povijest ostaje sačuvana.",
            "Da", "Odustani");
        if (!confirm) return;

        await RunAsync(() => api.EndMembershipAsync(_memberId));
    }

    [RelayCommand]
    private async Task AddToGroupAsync()
    {
        ErrorMessage = "";
        List<GroupSummary> groups;
        try { groups = await api.GetGroupsAsync(); }
        catch (ApiException ex) { ErrorMessage = ex.Message; return; }

        var already = _groups.Where(g => g.LeftOn is null).Select(g => g.GroupId).ToHashSet();
        var choices = groups.Where(g => g.IsActive && !already.Contains(g.Id)).ToList();
        if (choices.Count == 0)
        {
            ErrorMessage = "Nema grupe u koju se član može dodati.";
            return;
        }

        var labels = choices.Select(g => $"{g.Name} ({g.SportName})").ToArray();
        var picked = await Shell.Current.DisplayActionSheet("Dodaj u grupu", "Odustani", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return;

        await RunAsync(() => api.JoinGroupAsync(choices[index].Id, _memberId));
    }

    [RelayCommand]
    private async Task LeaveGroupAsync(MemberGroupItem? item)
    {
        if (item is null) return;

        var confirm = await Shell.Current.DisplayAlert(
            "Izlazak iz grupe",
            $"Maknuti {FullName} iz grupe {item.Title}?",
            "Da", "Odustani");
        if (!confirm) return;

        await RunAsync(() => api.LeaveGroupAsync(item.GroupId, _memberId));
    }

    /// <summary>Runs a change, shows what the server says if it refuses, and reloads the screen.</summary>
    private async Task RunAsync(Func<Task> change)
    {
        ErrorMessage = "";
        try { await change(); }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        await ReloadAsync();
    }
}
