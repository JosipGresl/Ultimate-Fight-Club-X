using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiGroupDetailPage : ContentPage
{
    private readonly ApiGroupDetailViewModel _viewModel;

    public ApiGroupDetailPage(ApiGroupDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    private async void OnRemoveMember(object? sender, EventArgs e)
    {
        if (sender is BindableObject { BindingContext: GroupMemberRow row })
            await _viewModel.RemoveMemberCommand.ExecuteAsync(row);
    }

    private async void OnRemoveTrainer(object? sender, EventArgs e)
    {
        if (sender is BindableObject { BindingContext: GroupTrainerRow row })
            await _viewModel.RemoveTrainerCommand.ExecuteAsync(row);
    }
}
