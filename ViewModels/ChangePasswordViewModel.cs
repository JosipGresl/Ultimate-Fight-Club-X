using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>Changing your own password. Everyone who is signed in can open it (staff from "Pregled", members from "Profil").</summary>
public partial class ChangePasswordViewModel(ApiClient api, AppNavigator navigator) : ObservableObject
{
    /// <summary>The person signed in with a password an admin gave them and has to choose their own first.</summary>
    public bool IsForced { get; } = navigator.IsOutsideApp;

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
            var login = await api.ChangePasswordAsync(CurrentPassword, NewPassword);
            CurrentPassword = "";
            NewPassword = "";
            RepeatPassword = "";
            if (IsForced)
            {
                navigator.Continue(login);
                return;
            }
            SavedMessage = "Lozinka je promijenjena. Svi drugi uređaji su odjavljeni.";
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

    [RelayCommand]
    private Task SignOutAsync() => navigator.SignOutAsync();
}
