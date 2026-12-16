using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class GroupRowItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public bool IsInactive { get; init; }
}

/// <summary>The list of groups with "new sport" and "new group". Reached by an admin from the Dolasci tab.</summary>
public partial class ApiGroupsViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<GroupRowItem> Groups { get; } = new();

    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private GroupRowItem? selected;

    partial void OnSelectedChanged(GroupRowItem? value)
    {
        if (value is not null) _ = OpenAsync(value);
    }

    private async Task OpenAsync(GroupRowItem item)
    {
        try { await Shell.Current.GoToAsync($"apigroup?groupId={item.Id}"); }
        finally { Selected = null; }   // so the same row can be tapped again
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var groups = GroupTexts.Sort(await api.GetGroupsAsync());
            Groups.Clear();
            foreach (var g in groups)
                Groups.Add(new GroupRowItem { Id = g.Id, Name = g.Name, Subtitle = GroupTexts.Subtitle(g), IsInactive = !g.IsActive });
            IsEmpty = Groups.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    [RelayCommand]
    private async Task NewSportAsync()
    {
        ErrorMessage = "";
        var name = await Shell.Current.DisplayPromptAsync("Novi sport", "Naziv sporta", "Spremi", "Odustani", maxLength: GroupTexts.MaxNameLength);
        if (name is null) return;   // cancelled

        var error = GroupTexts.ValidateName(name);
        if (error is not null) { ErrorMessage = error; return; }

        try { await api.CreateSportAsync(name.Trim()); }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
    }

    [RelayCommand]
    private async Task NewGroupAsync()
    {
        ErrorMessage = "";
        List<SportInfo> sports;
        try { sports = (await api.GetSportsAsync()).Where(s => s.IsActive).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (ApiException ex) { ErrorMessage = ex.Message; return; }

        if (sports.Count == 0)
        {
            ErrorMessage = "Prvo dodaj sport (gumb \"Novi sport\").";
            return;
        }

        var labels = sports.Select(s => s.Name).ToArray();
        var picked = await Shell.Current.DisplayActionSheet("Sport nove grupe", "Odustani", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return;

        var name = await Shell.Current.DisplayPromptAsync("Nova grupa", "Naziv grupe", "Spremi", "Odustani", maxLength: GroupTexts.MaxNameLength);
        if (name is null) return;

        var error = GroupTexts.ValidateName(name);
        if (error is not null) { ErrorMessage = error; return; }

        try
        {
            await api.CreateGroupAsync(sports[index].Id, name.Trim());
            await LoadAsync();
        }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
    }
}
