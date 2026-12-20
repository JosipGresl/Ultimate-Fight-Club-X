using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>The club settings. Reached by an admin from the "Pregled" tab.</summary>
public partial class ApiClubSettingsViewModel(ApiClient api) : ObservableObject
{
    private bool _loaded;

    [ObservableProperty] private string timezone = "";
    [ObservableProperty] private string medicalMonths = "";
    [ObservableProperty] private string membershipDays = "";
    [ObservableProperty] private string medicalDays = "";
    [ObservableProperty] private string currencyText = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string savedMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        SavedMessage = "";
        IsBusy = true;
        try
        {
            Show(await api.GetClubSettingsAsync());
            _loaded = true;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    private void Show(ClubSettingsInfo settings)
    {
        Timezone = settings.Timezone;
        MedicalMonths = settings.MedicalValidityMonths.ToString();
        MembershipDays = ClubSettingsTexts.DaysText(settings.MembershipReminderDays);
        MedicalDays = ClubSettingsTexts.DaysText(settings.MedicalReminderDays);
        CurrencyText = $"Valuta kluba: {settings.Currency} (ne mijenja se ovdje)";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";
        SavedMessage = "";

        if (!_loaded)
        {
            // Saving before the settings arrived would overwrite them with the empty fields.
            ErrorMessage = "Postavke se još nisu učitale. Vrati se natrag i otvori ekran ponovno.";
            return;
        }

        if (!ClubSettingsTexts.TryBuild(Timezone, MedicalMonths, MembershipDays, MedicalDays, out var request, out var problem))
        {
            ErrorMessage = problem ?? "Provjeri unos.";
            return;
        }

        IsBusy = true;
        try
        {
            Show(await api.SaveClubSettingsAsync(request!));   // shows what the server kept (days sorted, no repeats)
            SavedMessage = "Spremljeno.";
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
