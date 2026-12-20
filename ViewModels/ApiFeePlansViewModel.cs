using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class FeePlanRowItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Sports { get; init; } = "";
    public string Price { get; init; } = "";
    public string Validity { get; init; } = "";
    public bool IsEnded { get; init; }
}

/// <summary>The price list (cjenik): which price applies for how many sports. Reached by an admin from the "Članarine" tab.</summary>
public partial class ApiFeePlansViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<FeePlanRowItem> Items { get; } = new();

    [ObservableProperty] private bool showEnded;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private FeePlanRowItem? selected;

    partial void OnShowEndedChanged(bool value) => _ = LoadAsync();

    partial void OnSelectedChanged(FeePlanRowItem? value)
    {
        if (value is not null) _ = OpenAsync(value);
    }

    private async Task OpenAsync(FeePlanRowItem item)
    {
        try { await Shell.Current.GoToAsync($"apifeeplanform?planId={item.Id}"); }
        finally { Selected = null; }   // so the same row can be tapped again
    }

    [RelayCommand]
    private Task NewPlanAsync() => Shell.Current.GoToAsync("apifeeplanform");

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var plans = FeePlanTexts.Sort(await api.GetFeePlansAsync(ShowEnded), today);

            Items.Clear();
            foreach (var plan in plans)
                Items.Add(new FeePlanRowItem
                {
                    Id = plan.Id,
                    Name = plan.Name,
                    Sports = FeePlanTexts.SportsText(plan.MinSports, plan.MaxSports),
                    Price = FeePlanTexts.Price(plan),
                    Validity = FeePlanTexts.ValidityText(plan, today),
                    IsEnded = FeePlanTexts.IsEnded(plan, today)
                });
            IsEmpty = Items.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }
}
