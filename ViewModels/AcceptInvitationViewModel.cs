using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>
/// "I have an invitation": the person enters the code they were sent, picks a password and is signed in.
/// The server address is asked here too, because on a fresh phone it has not been entered yet.
/// </summary>
public partial class AcceptInvitationViewModel : ObservableObject
{
    private readonly ApiClient _api;
    private readonly ServerSettings _server;
    private readonly AppNavigator _navigator;

    [ObservableProperty] private string serverAddress;
    [ObservableProperty] private string code = "";
    [ObservableProperty] private string displayName = "";
    [ObservableProperty] private string password = "";
    [ObservableProperty] private string repeatPassword = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;

    /// <summary>The address is asked for only when the app was not built for one server.</summary>
    public bool AsksForServer => !_server.IsFixed;

    public AcceptInvitationViewModel(ApiClient api, ServerSettings server, AppNavigator navigator)
    {
        _api = api;
        _server = server;
        _navigator = navigator;
        serverAddress = server.Text;
    }

    [RelayCommand]
    private async Task AcceptAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";

        if (!_server.TrySet(ServerAddress, out var addressError))
        {
            ErrorMessage = addressError;
            return;
        }
        ServerAddress = _server.Text;

        var problem = InvitationTexts.ValidateAccept(Code, DisplayName, Password, RepeatPassword);
        if (problem is not null)
        {
            ErrorMessage = problem;
            return;
        }

        IsBusy = true;
        try
        {
            var accepted = await _api.AcceptInvitationAsync(Code, Password, DisplayName);

            // The account exists now, so the person is signed in straight away with what they just typed.
            try
            {
                var login = await _api.LoginAsync(accepted.Email, Password);
                Password = "";
                RepeatPassword = "";
                _navigator.Continue(login);
            }
            catch (ApiException ex)
            {
                ErrorMessage = $"Pozivnica je prihvaćena, ali prijava nije uspjela: {ex.Message} Vrati se na prijavu i prijavi se e-poštom {accepted.Email}.";
            }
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
