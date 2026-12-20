using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiMemberDocumentsPage : ContentPage
{
    private readonly ApiMemberDocumentsViewModel _viewModel;

    public ApiMemberDocumentsPage(ApiMemberDocumentsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    private async void OnOpen(object? sender, EventArgs e)
    {
        if (sender is BindableObject { BindingContext: DocumentItem item })
            await _viewModel.OpenCommand.ExecuteAsync(item);
    }

    private async void OnDelete(object? sender, EventArgs e)
    {
        if (sender is BindableObject { BindingContext: DocumentItem item })
            await _viewModel.DeleteCommand.ExecuteAsync(item);
    }
}
