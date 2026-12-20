using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiFeePlanFormPage : ContentPage
{
    public ApiFeePlanFormPage(ApiFeePlanFormViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
