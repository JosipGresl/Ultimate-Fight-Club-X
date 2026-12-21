using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>
/// The "Više" tab: everything that is not a daily screen, in one tidy menu. Only an admin sees the
/// administration part; the server refuses everyone else anyway.
/// </summary>
public partial class ApiMenuViewModel(ApiClient api, AppNavigator navigator, UserContext user) : ObservableObject
{
    public bool IsAdmin => user.IsAdmin;

    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string infoMessage = "";
    [ObservableProperty] private bool isRunningReminders;

    [RelayCommand]
    private Task OpenCompetitionsAsync() => Shell.Current.GoToAsync("apicompetitions");

    [RelayCommand]
    private Task OpenNotificationsAsync() => Shell.Current.GoToAsync("apinotifications");

    [RelayCommand]
    private Task OpenInvitationsAsync() => Shell.Current.GoToAsync("apiinvitations");

    [RelayCommand]
    private Task OpenSettingsAsync() => Shell.Current.GoToAsync("apiclubsettings");

    [RelayCommand]
    private Task OpenAccountsAsync() => Shell.Current.GoToAsync("apiaccounts");

    [RelayCommand]
    private Task OpenAuditLogAsync() => Shell.Current.GoToAsync("apiauditlog");

    [RelayCommand]
    private Task OpenChangePasswordAsync() => Shell.Current.GoToAsync("apichangepassword");

    /// <summary>Writes the reminders now instead of waiting for the hourly run. Running it again changes nothing.</summary>
    [RelayCommand]
    private async Task RunRemindersAsync()
    {
        if (IsRunningReminders) return;
        ErrorMessage = "";
        InfoMessage = "";
        IsRunningReminders = true;
        try { InfoMessage = RecordTexts.ReminderResult(await api.RunRemindersAsync()); }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRunningReminders = false; }
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (!await Shell.Current.DisplayAlert("Odjava", "Odjaviti se iz aplikacije?", "Odjavi me", "Odustani"))
            return;

        await navigator.SignOutAsync();
    }
}
