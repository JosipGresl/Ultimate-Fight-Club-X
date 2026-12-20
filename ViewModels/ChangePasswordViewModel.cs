using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>Changing your own password. Everyone who is signed in can open it (staff from "Pregled", members from "Profil").</summary>
public partial class ChangePasswordViewModel(ApiClient api) : ObservableObject
{
    [ObservableProperty] private string currentPassword = "";
    [ObservableProperty] private string newPassword = "";
    [ObservableProperty] private string repeatPassword = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string savedMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";
        SavedMessage = "";

        var problem = AccountTexts.ValidateChange(CurrentPassword, NewPassword, RepeatPassword);
        if (problem is not null)
        {
            ErrorMessage = problem;
            return;
        }

        IsBusy = true;
        try
        {
            await api.ChangePasswordAsync(CurrentPassword, NewPassword);
            CurrentPassword = "";
            NewPassword = "";
            RepeatPassword = "";
            SavedMessage = "Lozinka je promijenjena. Sljedeći put se prijavi novom lozinkom.";
        }
        catch (ApiException ex)
        {
            ErrorMessage = MemberRules.Describe(ex);   // e.g. "Trenutna lozinka nije točna."
        }
        finally
        {
            IsBusy = false;
        }
    }
}
