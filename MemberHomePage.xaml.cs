using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class MemberHomePage : ContentPage
{
    private readonly MemberHomeViewModel _viewModel;

    public MemberHomePage(MemberHomeViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    // Members are not in the Shell (they have their own NavigationPage), so the page is pushed on that.
    private async void OnChangePasswordClicked(object? sender, EventArgs e)
    {
        var services = Handler?.MauiContext?.Services;
        if (services is null) return;
        await Navigation.PushAsync(services.GetRequiredService<ChangePasswordPage>());
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }
}
