using Ultimate_Fight_Club_X.ViewModels;

namespace Ultimate_Fight_Club_X;

public partial class ApiCompetitionEntryPage : ContentPage
{
    public ApiCompetitionEntryPage(ApiCompetitionEntryViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
