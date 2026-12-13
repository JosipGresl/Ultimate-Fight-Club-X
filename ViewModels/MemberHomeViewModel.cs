using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>Placeholder home for members and guardians. The real profile screen comes in the next step.</summary>
public partial class MemberHomeViewModel(ApiClient api, AppNavigator navigator) : ObservableObject
{
    [ObservableProperty] private string greeting = "";
    [ObservableProperty] private string summary = "";
    [ObservableProperty] private string errorMessage = "";

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        try
        {
            var overview = await api.GetOverviewAsync();
            Greeting = $"Bok, {overview.DisplayName}!";
            Summary = overview.Members.Count == 0
                ? "Nema povezanih članova."
                : "Povezani članovi: " + string.Join(", ", overview.Members.Select(m => m.FullName));
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;   // an expired session is handled app-wide and shows the login page
        }
    }

    [RelayCommand]
    private Task SignOutAsync() => navigator.SignOutAsync();
}
