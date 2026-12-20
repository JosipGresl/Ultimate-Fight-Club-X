using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class LoginPage : ContentPage
{
    public LoginPage(LoginViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    private async void OnHaveInvitation(object? sender, EventArgs e)
    {
        var services = Handler?.MauiContext?.Services;
        if (services is null) return;
        await Navigation.PushAsync(services.GetRequiredService<AcceptInvitationPage>());
    }
}
