using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    private readonly ApiClient _api;
    private readonly ServerSettings _server;
    private readonly AppNavigator _navigator;

    [ObservableProperty] private string serverAddress;
    [ObservableProperty] private string email = "";
    [ObservableProperty] private string password = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;

    public bool IsNotBusy => !IsBusy;

    /// <summary>The address is asked for only when the app was not built for one server.</summary>
    public bool AsksForServer => !_server.IsFixed;

    public LoginViewModel(ApiClient api, ServerSettings server, AppNavigator navigator)
    {
        _api = api;
        _server = server;
        _navigator = navigator;
        serverAddress = server.Text;
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";

        if (!_server.TrySet(ServerAddress, out var addressError))
        {
            ErrorMessage = addressError;
            return;
        }
        ServerAddress = _server.Text;

        if (string.IsNullOrWhiteSpace(Email) || string.IsNullOrEmpty(Password))
        {
            ErrorMessage = "Upiši e-poštu i lozinku.";
            return;
        }

        IsBusy = true;
        try
        {
            var response = await _api.LoginAsync(Email, Password);
            Password = "";                       // not kept in memory longer than needed
            _navigator.Continue(response);
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
