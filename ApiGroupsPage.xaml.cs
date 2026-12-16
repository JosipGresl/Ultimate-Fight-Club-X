using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiGroupsPage : ContentPage
{
    private readonly ApiGroupsViewModel _viewModel;

    public ApiGroupsPage(ApiGroupsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();   // also after coming back from a group
    }
}
