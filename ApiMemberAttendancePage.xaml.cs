using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiMemberAttendancePage : ContentPage
{
    public ApiMemberAttendancePage(ApiMemberAttendanceViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
