using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class CompetitionEntryRowItem
{
    public long MemberId { get; init; }
    public string Name { get; init; } = "";
    public string Line { get; init; } = "";
}

/// <summary>One competition: its details, publishing, and the members of the club who take part with their results.</summary>
public partial class ApiCompetitionDetailViewModel(ApiClient api) : ObservableObject, IQueryAttributable
{
    private long _competitionId;
    private CompetitionInfo? _competition;
    private string? _sportName;
    private List<CompetitionEntryInfo> _entries = [];

    public ObservableCollection<CompetitionEntryRowItem> Entries { get; } = new();

    [ObservableProperty] private string name = "";
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private string phaseText = "";
    [ObservableProperty] private string deadlineText = "";
    [ObservableProperty] private string publishText = "";
    [ObservableProperty] private string description = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLink))] private Uri? link;
    [ObservableProperty] private bool canPublish;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasEntries))] private bool noEntries;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string infoMessage = "";
    [ObservableProperty] private bool isRefreshing;

    /// <summary>Only a plain https address is offered as a link, see SafeLink.</summary>
    public bool HasLink => Link is not null;

    public bool HasEntries => !NoEntries;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("competitionId", out var value))
        {
            _competitionId = Convert.ToInt64(value);
            _ = LoadAsync();
        }
    }

    /// <summary>The status and result of one member of the list.</summary>
    [RelayCommand]
    private Task OpenEntryAsync(CompetitionEntryRowItem? row) =>
        row is null ? Task.CompletedTask : Shell.Current.GoToAsync($"apicompetitionentry?competitionId={_competitionId}&memberId={row.MemberId}");

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        InfoMessage = "";
        await ReloadAsync();
    }

    /// <summary>Reads the screen again without wiping a message that an action has just set.</summary>
    private async Task ReloadAsync()
    {
        if (_competitionId == 0) return;

        IsRefreshing = true;
        try
        {
            var competition = await api.GetCompetitionAsync(_competitionId);
            var sports = await api.GetSportsAsync();
            var entries = await api.GetCompetitionEntriesAsync(_competitionId);

            _competition = competition;
            _sportName = CompetitionTexts.SportName(competition.SportId, sports);
            _entries = entries;

            Name = competition.Name;
            Subtitle = CompetitionTexts.Subtitle(competition, _sportName);
            PhaseText = ProfileTexts.CompetitionPhase(competition.Phase);
            DeadlineText = CompetitionTexts.DeadlineText(competition);
            PublishText = CompetitionTexts.PublishText(competition.IsPublished);
            Description = competition.Description ?? "";
            SafeLink.TryGet(competition.ExternalUrl, out var uri);
            Link = uri;
            CanPublish = !competition.IsPublished;

            Entries.Clear();
            foreach (var e in entries)
                Entries.Add(new CompetitionEntryRowItem { MemberId = e.MemberId, Name = e.MemberName, Line = CompetitionTexts.EntryLine(e) });
            NoEntries = Entries.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    [RelayCommand]
    private Task EditAsync() =>
        _competition is null ? Task.CompletedTask : Shell.Current.GoToAsync($"apicompetitionform?competitionId={_competitionId}");

    /// <summary>Makes the competition visible to members and notifies them. It cannot be taken back, so it is confirmed first.</summary>
    [RelayCommand]
    private async Task PublishAsync()
    {
        var competition = _competition;
        if (competition is null || competition.IsPublished) return;

        if (!await Shell.Current.DisplayAlert("Objava natjecanja", CompetitionTexts.PublishConfirm(competition, _sportName), "Objavi", "Odustani"))
            return;

        ErrorMessage = "";
        InfoMessage = "";
        try
        {
            await api.PublishCompetitionAsync(_competitionId);
            InfoMessage = "Natjecanje je objavljeno, članovi su obaviješteni.";
        }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task AddMemberAsync()
    {
        ErrorMessage = "";
        InfoMessage = "";
        List<MemberSummary> all;
        try { all = await api.GetMembersAsync(includeLeft: false); }
        catch (ApiException ex) { ErrorMessage = ex.Message; return; }

        var choices = CompetitionTexts.AvailableMembers(all, _entries);
        if (choices.Count == 0) { ErrorMessage = "Nema člana kojeg se može dodati na popis."; return; }

        var labels = choices.Select(m => m.FullName).ToArray();
        var picked = await Shell.Current.DisplayActionSheet("Dodaj člana na popis", "Odustani", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return;

        try { await api.AddCompetitionEntryAsync(_competitionId, choices[index].Id); }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
        await ReloadAsync();
    }

    public void ReportLinkError() => ErrorMessage = "Poveznicu nije moguće otvoriti.";
}
