using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public record StatusOption(string Code, string Label);

/// <summary>The status, category and result of one member at one competition.</summary>
public partial class ApiCompetitionEntryViewModel(ApiClient api) : ObservableObject, IQueryAttributable
{
    private long _competitionId;
    private long _memberId;
    private DateOnly _startsOn;
    private bool _loaded;   // false until the competition and the entry have been fetched

    public ObservableCollection<StatusOption> Statuses { get; } =
        new(CompetitionTexts.Statuses.Select(s => new StatusOption(s, CompetitionTexts.StatusLabel(s))));

    [ObservableProperty] private string memberName = "";
    [ObservableProperty] private string competitionName = "";
    [ObservableProperty] private StatusOption? selectedStatus;
    [ObservableProperty] private string category = "";
    [ObservableProperty] private string placement = "";
    [ObservableProperty] private string resultNote = "";
    [ObservableProperty] private string hint = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("competitionId", out var competition) && query.TryGetValue("memberId", out var member))
        {
            _competitionId = Convert.ToInt64(competition);
            _memberId = Convert.ToInt64(member);
            _loaded = false;
            _ = LoadAsync();
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            var competition = await api.GetCompetitionAsync(_competitionId);
            var entry = (await api.GetCompetitionEntriesAsync(_competitionId)).FirstOrDefault(e => e.MemberId == _memberId);
            if (entry is null) { ErrorMessage = "Član više nije na popisu."; return; }

            _startsOn = competition.StartsOn;
            CompetitionName = competition.Name;
            MemberName = entry.MemberName;
            SelectedStatus = Statuses.FirstOrDefault(s => s.Code == entry.Status);
            Category = entry.Category ?? "";
            Placement = entry.Placement?.ToString() ?? "";
            ResultNote = entry.ResultNote ?? "";
            Hint = CompetitionTexts.CanRecordResult(_startsOn, DateOnly.FromDateTime(DateTime.Today))
                ? "Mjesto i bilješka upisuju se samo za člana koji je nastupio."
                : $"Natjecanje počinje {ProfileTexts.Date(_startsOn)}. Rezultat se može upisati od tog dana.";
            _loaded = true;
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";

        if (!_loaded)
        {
            // Saving now would send empty values over the entry.
            ErrorMessage = "Prijava se još nije učitala. Vrati se natrag i otvori je ponovno.";
            return;
        }

        var form = new CompetitionEntryForm(SelectedStatus?.Code, Category, Placement, ResultNote);
        if (!CompetitionTexts.TryBuildEntry(form, _startsOn, DateOnly.FromDateTime(DateTime.Today), out var request, out var problem))
        {
            ErrorMessage = problem ?? "Provjeri unos.";
            return;
        }

        IsBusy = true;
        try
        {
            await api.UpdateCompetitionEntryAsync(_competitionId, _memberId, request!);
            await Shell.Current.GoToAsync("..");
        }
        catch (ApiException ex)
        {
            ErrorMessage = MemberRules.Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
