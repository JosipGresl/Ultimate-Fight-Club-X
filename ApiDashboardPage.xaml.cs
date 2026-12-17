using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiDashboardPage : ContentPage
{
    private readonly ApiDashboardViewModel _viewModel;

    public ApiDashboardPage(ApiDashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }

    private async void OnInactiveTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Element { BindingContext: InactiveRowItem item })
            await _viewModel.OpenMemberCommand.ExecuteAsync(item);
    }
}
