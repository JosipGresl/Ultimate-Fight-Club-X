using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>A new price list entry, or a change to an existing one (admin only; the buttons that lead here are hidden for others).</summary>
public partial class ApiFeePlanFormViewModel(ApiClient api) : ObservableObject, IQueryAttributable
{
    private long? _planId;
    private bool _loaded = true;   // false while an existing plan is still being fetched

    [ObservableProperty] private string pageTitle = "Novi cjenik";
    [ObservableProperty] private string name = "";
    [ObservableProperty] private string minSports = "1";
    [ObservableProperty] private string maxSports = "";
    [ObservableProperty] private string amount = "";
    [ObservableProperty] private string amountLabel = "Iznos po razdoblju (EUR)";
    [ObservableProperty] private string periodMonths = "1";
    [ObservableProperty] private DateTime validFrom = DateTime.Today;
    [ObservableProperty] private bool hasEnd;
    [ObservableProperty] private DateTime validUntil = DateTime.Today.AddYears(1);
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("planId", out var value))
        {
            _planId = Convert.ToInt64(value);
            _loaded = false;
            _ = LoadForEditAsync(_planId.Value);
        }
    }

    private async Task LoadForEditAsync(long id)
    {
        try
        {
            // There is no call for a single plan, so the list (with the ended ones) is searched.
            var plan = (await api.GetFeePlansAsync(includeEnded: true)).FirstOrDefault(p => p.Id == id);
            if (plan is null) { ErrorMessage = "Cjenik nije pronađen."; return; }

            PageTitle = "Uredi cjenik";
            Name = plan.Name;
            MinSports = plan.MinSports.ToString();
            MaxSports = plan.MaxSports?.ToString() ?? "";
            Amount = plan.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
            AmountLabel = $"Iznos po razdoblju ({plan.Currency})";
            PeriodMonths = plan.PeriodMonths.ToString();
            ValidFrom = plan.ValidFrom.ToDateTime(TimeOnly.MinValue);
            HasEnd = plan.ValidUntil is not null;
            if (plan.ValidUntil is { } until) ValidUntil = until.ToDateTime(TimeOnly.MinValue);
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
            // Saving now would send empty values over the plan (or, worse, make a second plan).
            ErrorMessage = "Cjenik se još nije učitao. Vrati se natrag i otvori ga ponovno.";
            return;
        }

        var form = new FeePlanForm(Name, MinSports, MaxSports, Amount, PeriodMonths,
            DateOnly.FromDateTime(ValidFrom), HasEnd ? DateOnly.FromDateTime(ValidUntil) : null);
        if (!FeePlanTexts.TryBuild(form, out var request, out var problem))
        {
            ErrorMessage = problem ?? "Provjeri unos.";
            return;
        }

        IsBusy = true;
        try
        {
            if (_planId is { } id) await api.UpdateFeePlanAsync(id, request!);
            else await api.CreateFeePlanAsync(request!);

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
