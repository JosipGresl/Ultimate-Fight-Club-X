using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiCompetitionDetailPage : ContentPage
{
    private readonly ApiCompetitionDetailViewModel _viewModel;

    public ApiCompetitionDetailPage(ApiCompetitionDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();   // also after coming back from the form or from an entry
    }

    private async void OnEntryTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Element { BindingContext: CompetitionEntryRowItem row })
            await _viewModel.OpenEntryCommand.ExecuteAsync(row);
    }

    private async void OnOpenLink(object? sender, EventArgs e)
    {
        if (_viewModel.Link is not { } link) return;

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
