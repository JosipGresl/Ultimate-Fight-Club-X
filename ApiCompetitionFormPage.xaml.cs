using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiCompetitionFormPage : ContentPage
{
    private readonly ApiCompetitionFormViewModel _viewModel;

    public ApiCompetitionFormPage(ApiCompetitionFormViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.EnsureLoadedAsync();   // the sports for the picker; a competition to edit loads itself
    }
}
