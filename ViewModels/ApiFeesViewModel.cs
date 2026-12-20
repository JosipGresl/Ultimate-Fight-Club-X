using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public class FeeRowItem
{
    public long MemberId { get; init; }
    public string FullName { get; init; } = "";
    public string StatusText { get; init; } = "";
    public Color StatusColor { get; init; } = Colors.Gray;
    public string PendingText { get; init; } = "";
    public bool HasPending { get; init; }
}

/// <summary>The "Članarine" tab: where the membership of every current member stands, from one API call.</summary>
public partial class ApiFeesViewModel(ApiClient api, UserContext user) : ObservableObject
{
    private List<MembershipRow> _all = [];

    public ObservableCollection<FeeRowItem> Items { get; } = new();

    /// <summary>Only an admin manages the price list; the server refuses everyone else anyway.</summary>
    public bool IsAdmin => user.IsAdmin;

    [ObservableProperty] private bool onlyProblems;
    [ObservableProperty] private string summaryText = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private FeeRowItem? selected;

    partial void OnOnlyProblemsChanged(bool value) => ApplyFilter();

    partial void OnSelectedChanged(FeeRowItem? value)
    {
        if (value is not null) _ = OpenAsync(value);
    }

    private async Task OpenAsync(FeeRowItem item)
    {
        try { await Shell.Current.GoToAsync($"apifee?memberId={item.MemberId}"); }
        finally { Selected = null; }   // so the same row can be tapped again
    }

    [RelayCommand]
    private Task OpenPlansAsync() => Shell.Current.GoToAsync("apifeeplans");

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            _all = await api.GetMembershipsAsync();
            ApplyFilter();
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    private void ApplyFilter()
    {
        SummaryText = FeeTexts.Summary(_all);

        Items.Clear();
        foreach (var row in FeeTexts.Filter(_all, OnlyProblems))
        {
            var shown = FeeTexts.Row(row);
            Items.Add(new FeeRowItem
            {
                MemberId = row.MemberId,
                FullName = row.FullName,
                StatusText = shown.Text,
                StatusColor = ToneColors.For(shown.Tone),
                PendingText = FeeTexts.PendingText(row.Pending),
                HasPending = row.Pending is not null
            });
        }
        IsEmpty = Items.Count == 0;
    }
}
