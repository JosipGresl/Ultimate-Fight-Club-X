using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiFeePlansPage : ContentPage
{
    private readonly ApiFeePlansViewModel _viewModel;

    public ApiFeePlansPage(ApiFeePlansViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();   // also after coming back from the form
    }
}
