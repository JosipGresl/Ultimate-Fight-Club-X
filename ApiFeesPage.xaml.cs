using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiFeesPage : ContentPage
{
    private readonly ApiFeesViewModel _viewModel;

    public ApiFeesPage(ApiFeesViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();   // also after coming back from a member
    }
}
