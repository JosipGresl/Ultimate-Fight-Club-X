using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class CompetitionsPage : ContentPage
{
    private readonly CompetitionsViewModel _viewModel;

    public CompetitionsPage(CompetitionsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }

    private async void OnOpenLink(object? sender, EventArgs e)
    {
        if (sender is not BindableObject { BindingContext: CompetitionItem { Link: { } link } }) return;

        try
        {
            await Launcher.Default.OpenAsync(link);   // an https address only, see SafeLink
        }
        catch (Exception)
        {
            _viewModel.ReportLinkError();
        }
    }
}
