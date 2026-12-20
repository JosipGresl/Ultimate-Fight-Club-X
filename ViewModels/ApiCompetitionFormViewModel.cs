using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>One line of the sport picker; Id is null for "no sport", which means the competition is for everyone.</summary>
public record SportOption(long? Id, string Name);

/// <summary>A new competition, or a change to an existing one. Admin and trainers; the server refuses everyone else.</summary>
public partial class ApiCompetitionFormViewModel(ApiClient api) : ObservableObject, IQueryAttributable
{
    private static readonly SportOption NoSport = new(null, "Bez sporta (za sve članove)");

    private long? _competitionId;
    private int _generation;   // grows when the number of the competition to edit arrives, so an older load is dropped
    private Task? _loading;
    private bool _loaded;   // false until the sports (and, when editing, the competition) have been fetched

    public ObservableCollection<SportOption> Sports { get; } = new();

    [ObservableProperty] private string pageTitle = "Novo natjecanje";
    [ObservableProperty] private string name = "";
    [ObservableProperty] private string location = "";
    [ObservableProperty] private DateTime startsOn = DateTime.Today.AddDays(30);
    [ObservableProperty] private bool hasEnd;
    [ObservableProperty] private DateTime endsOn = DateTime.Today.AddDays(30);
    [ObservableProperty] private bool hasDeadline;
    [ObservableProperty] private DateTime registrationDeadline = DateTime.Today.AddDays(20);
    [ObservableProperty] private string description = "";
    [ObservableProperty] private string externalUrl = "";
    [ObservableProperty] private SportOption? selectedSport;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("competitionId", out var value)) return;

        _competitionId = Convert.ToInt64(value);
        _generation++;
        _loaded = false;
        _loading = null;   // a load that started before this number arrived was for a new competition
        _ = EnsureLoadedAsync();
    }

    /// <summary>Called by the page when it appears and by the query above; the work is done once, and again after a failure.</summary>
    public Task EnsureLoadedAsync()
    {
        if (_loaded) return Task.CompletedTask;
        if (_loading is { IsCompleted: false }) return _loading;
        return _loading = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var generation = _generation;
        var competitionId = _competitionId;
        try
        {
            var sports = await api.GetSportsAsync();
            CompetitionInfo? competition = null;
            if (competitionId is { } id) competition = await api.GetCompetitionAsync(id);
            if (generation != _generation) return;   // the page was pointed at another competition meanwhile

            ErrorMessage = "";
            Sports.Clear();
            Sports.Add(NoSport);
            // Inactive sports are not offered for a new competition, but one that is already chosen stays visible.
            foreach (var s in sports.Where(s => s.IsActive || s.Id == competition?.SportId))
                Sports.Add(new SportOption(s.Id, s.Name));
            SelectedSport = Sports.FirstOrDefault(s => s.Id == competition?.SportId) ?? NoSport;

            if (competition is not null)
            {
                PageTitle = "Uredi natjecanje";
                Name = competition.Name;
                Location = competition.Location ?? "";
                StartsOn = competition.StartsOn.ToDateTime(TimeOnly.MinValue);
                HasEnd = competition.EndsOn is not null;
                if (competition.EndsOn is { } end) EndsOn = end.ToDateTime(TimeOnly.MinValue);
                HasDeadline = competition.RegistrationDeadline is not null;
                if (competition.RegistrationDeadline is { } deadline) RegistrationDeadline = deadline.ToDateTime(TimeOnly.MinValue);
                Description = competition.Description ?? "";
                ExternalUrl = competition.ExternalUrl ?? "";
            }
            _loaded = true;
        }
        catch (ApiException ex)
        {
            if (generation == _generation) ErrorMessage = ex.Message;   // _loaded stays false: the next appearing tries again
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";

        if (!_loaded)
        {
            // Saving now would send empty values over the competition (or make a second one).
            ErrorMessage = "Natjecanje se još nije učitalo. Vrati se natrag i otvori ga ponovno.";
            return;
        }

        var form = new CompetitionForm(
            Name, Location, DateOnly.FromDateTime(StartsOn),
            HasEnd ? DateOnly.FromDateTime(EndsOn) : null,
            HasDeadline ? DateOnly.FromDateTime(RegistrationDeadline) : null,
            Description, ExternalUrl, SelectedSport?.Id);
        if (!CompetitionTexts.TryBuild(form, out var request, out var problem))
        {
            ErrorMessage = problem ?? "Provjeri unos.";
            return;
        }

        IsBusy = true;
        try
        {
            if (_competitionId is { } id) await api.UpdateCompetitionAsync(id, request!);
            else await api.CreateCompetitionAsync(request!);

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
