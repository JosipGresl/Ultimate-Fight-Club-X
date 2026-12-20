using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiAuditLogPage : ContentPage
{
    private readonly ApiAuditLogViewModel _viewModel;

    public ApiAuditLogPage(ApiAuditLogViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }
}
