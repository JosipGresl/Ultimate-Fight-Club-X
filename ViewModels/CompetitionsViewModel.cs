using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class CompetitionItem
{
    public string Name { get; init; } = "";
    public string WhenText { get; init; } = "";
    public string Location { get; init; } = "";
    public string PhaseText { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Only set for a plain https address; anything else is not offered as a link.</summary>
    public Uri? Link { get; init; }
    public bool HasLink => Link is not null;
}

public class HistoryItem
{
    public string Title { get; init; } = "";
    public string WhenText { get; init; } = "";
    public string StatusText { get; init; } = "";
    public string ResultText { get; init; } = "";
}

/// <summary>The "Natjecanja" tab: upcoming competitions with a link to the event page, and the member's own results.</summary>
public partial class CompetitionsViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<CompetitionItem> Upcoming { get; } = new();
    public ObservableCollection<HistoryItem> History { get; } = new();

    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var competitions = await api.GetCompetitionsAsync();
            var overview = await api.GetOverviewAsync();

            var history = new List<HistoryItem>();
            foreach (var member in overview.Members)
            {
                var entries = await api.GetMemberCompetitionsAsync(member.MemberId);
                foreach (var e in entries)
                {
                    history.Add(new HistoryItem
                    {
                        Title = overview.Members.Count > 1 ? $"{member.FullName}: {e.Name}" : e.Name,
                        WhenText = ProfileTexts.Date(e.StartsOn),
                        StatusText = ProfileTexts.EntryStatus(e.Status),
                        ResultText = ProfileTexts.Result(e.Category, e.Placement, e.ResultNote)
                    });
                }
            }

            Upcoming.Clear();
            foreach (var c in competitions)
            {
                SafeLink.TryGet(c.ExternalUrl, out var link);
                Upcoming.Add(new CompetitionItem
                {
                    Name = c.Name,
                    WhenText = ProfileTexts.DateRange(c.StartsOn, c.EndsOn),
                    Location = c.Location ?? "",
                    PhaseText = ProfileTexts.CompetitionPhase(c.Phase),
                    Description = c.Description ?? "",
                    Link = link
                });
            }

            History.Clear();
            foreach (var h in history) History.Add(h);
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

    public void ReportLinkError() => ErrorMessage = "Poveznicu nije moguće otvoriti.";
}
