using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class StaffCompetitionRowItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string PhaseText { get; init; } = "";
    public string PublishText { get; init; } = "";
    public bool IsPublished { get; init; }
    public bool IsFinished { get; init; }
}

/// <summary>The competitions of the club for admin and trainers, published or not. Reached from the "Pregled" tab.</summary>
public partial class ApiCompetitionsViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<StaffCompetitionRowItem> Items { get; } = new();

    [ObservableProperty] private bool showPast;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private StaffCompetitionRowItem? selected;

    partial void OnShowPastChanged(bool value) => _ = LoadAsync();

    partial void OnSelectedChanged(StaffCompetitionRowItem? value)
    {
        if (value is not null) _ = OpenAsync(value);
    }

    private async Task OpenAsync(StaffCompetitionRowItem item)
    {
        try { await Shell.Current.GoToAsync($"apicompetition?competitionId={item.Id}"); }
        finally { Selected = null; }   // so the same row can be tapped again
    }

    [RelayCommand]
    private Task NewCompetitionAsync() => Shell.Current.GoToAsync("apicompetitionform");

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var competitions = CompetitionTexts.Sort(await api.ListCompetitionsAsync(ShowPast));
            var sports = await api.GetSportsAsync();

            Items.Clear();
            foreach (var c in competitions)
                Items.Add(new StaffCompetitionRowItem
                {
                    Id = c.Id,
                    Name = c.Name,
                    Subtitle = CompetitionTexts.Subtitle(c, CompetitionTexts.SportName(c.SportId, sports)),
                    PhaseText = ProfileTexts.CompetitionPhase(c.Phase),
                    PublishText = CompetitionTexts.PublishText(c.IsPublished),
                    IsPublished = c.IsPublished,
                    IsFinished = c.Phase == "Finished"
                });
            IsEmpty = Items.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }
}
