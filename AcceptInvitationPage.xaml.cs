using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class AcceptInvitationPage : ContentPage
{
    public AcceptInvitationPage(AcceptInvitationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
