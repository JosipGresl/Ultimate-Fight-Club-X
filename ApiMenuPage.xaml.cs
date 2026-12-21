using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiMenuPage : ContentPage
{
    public ApiMenuPage(ApiMenuViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
