using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiAttendancePage : ContentPage
{
    private readonly ApiAttendanceViewModel _viewModel;

    public ApiAttendancePage(ApiAttendanceViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }

    // One tap on a member's button moves them to the next status (present → absent → excused).
    private void OnStatusClicked(object? sender, EventArgs e)
    {
        if (sender is Button { BindingContext: AttendanceRowItem row }) row.Cycle();
    }
}
