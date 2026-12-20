using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiCompetitionsPage : ContentPage
{
    private readonly ApiCompetitionsViewModel _viewModel;

    public ApiCompetitionsPage(ApiCompetitionsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();   // also after coming back from the form or the detail
    }
}
