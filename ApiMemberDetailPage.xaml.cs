using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiMemberDetailPage : ContentPage
{
    private readonly ApiMemberDetailViewModel _viewModel;

    public ApiMemberDetailPage(ApiMemberDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();   // also after coming back from the edit form
    }

    private async void OnRemoveAccount(object? sender, EventArgs e)
    {
        if (sender is BindableObject { BindingContext: MemberAccountItem item })
            await _viewModel.RemoveAccountCommand.ExecuteAsync(item);
    }

    private async void OnLeaveGroup(object? sender, EventArgs e)
    {
        if (sender is BindableObject { BindingContext: MemberGroupItem item })
            await _viewModel.LeaveGroupCommand.ExecuteAsync(item);
    }
}
