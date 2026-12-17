using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public class MemberRowItem
{
    public long Id { get; init; }
    public string FullName { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public bool IsFormer { get; init; }
}

/// <summary>The "Članovi" tab, reading from the API. A trainer sees only the members of their own groups.</summary>
public partial class ApiMembersViewModel(ApiClient api, UserContext user) : ObservableObject
{
    private List<MemberSummary> _all = [];

    public ObservableCollection<MemberRowItem> Members { get; } = new();

    public bool CanAdd => user.IsAdmin;

    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private bool showFormer;
    [ObservableProperty] private string countText = "";
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private MemberRowItem? selected;

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnShowFormerChanged(bool value) => ApplyFilter();

    partial void OnSelectedChanged(MemberRowItem? value)
    {
        if (value is not null) _ = OpenAsync(value);
    }

    private async Task OpenAsync(MemberRowItem item)
    {
        try { await Shell.Current.GoToAsync($"apimember?memberId={item.Id}"); }
        finally { Selected = null; }   // so the same row can be tapped again
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            _all = await api.GetMembersAsync(includeLeft: true);
            ApplyFilter();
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

    private void ApplyFilter()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var shown = MemberRules.Filter(_all, SearchText, ShowFormer);

        Members.Clear();
        foreach (var m in shown)
        {
            Members.Add(new MemberRowItem
            {
                Id = m.Id,
                FullName = m.FullName,
                Subtitle = MemberRules.Subtitle(m, today),
                IsFormer = m.LeftOn is not null
            });
        }

        CountText = $"Prikazano: {shown.Count}";
        IsEmpty = shown.Count == 0;
    }

    [RelayCommand]
    private Task AddMemberAsync() => Shell.Current.GoToAsync("apimemberform");
}
