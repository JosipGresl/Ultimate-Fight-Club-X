using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiMemberFormPage : ContentPage
{
    public ApiMemberFormPage(ApiMemberFormViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
