using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>
/// One member's membership. An admin issues the next period (the price follows from the member's sports)
/// and records the cash payment; a trainer only sees the standing, without amounts.
/// </summary>
public partial class ApiFeeDetailViewModel(ApiClient api, UserContext user) : ObservableObject, IQueryAttributable
{
    private long _memberId;
    private PeriodInfo? _pending;

    [ObservableProperty] private string fullName = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private Color statusColor = Colors.Gray;
    [ObservableProperty] private string pendingText = "";
    [ObservableProperty] private bool hasPending;
    [ObservableProperty] private bool canIssue;
    [ObservableProperty] private bool canPayCash;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string infoMessage = "";
    [ObservableProperty] private bool isRefreshing;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("memberId", out var value))
        {
            _memberId = Convert.ToInt64(value);
            _ = LoadAsync();
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        await ReloadAsync();
    }

    /// <summary>Reads the screen again without wiping an error that an action has just set.</summary>
    private async Task ReloadAsync()
    {
        if (_memberId == 0) return;

        IsRefreshing = true;
        try
        {
            var member = await api.GetMemberAsync(_memberId);
            var status = await api.GetMembershipAsync(_memberId);

            FullName = member.FullName;
            var shown = FeeTexts.Standing(status.Standing, status.PaidUntil, status.DaysLeft);
            StatusText = shown.Text;
            StatusColor = ToneColors.For(shown.Tone);

            _pending = status.Pending;
            HasPending = _pending is not null;
            PendingText = FeeTexts.PendingText(_pending);

            var active = member.LeftOn is null;
            CanIssue = user.IsAdmin && active && _pending is null;
            CanPayCash = user.IsAdmin && _pending is not null;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    [RelayCommand]
    private async Task IssueAsync()
    {
        InfoMessage = "";
        await RunAsync(async () =>
        {
            var period = await api.CreatePeriodAsync(_memberId);
            InfoMessage = "Članarina je izdana. " + FeeTexts.PendingText(period);
        });
    }

    [RelayCommand]
    private async Task PayCashAsync()
    {
        if (_pending is null) return;

        var confirm = await Shell.Current.DisplayAlert(
            "Gotovinska uplata", FeeTexts.CashConfirm(FullName, _pending), "Da", "Odustani");
        if (!confirm) return;

        InfoMessage = "";
        await RunAsync(async () =>
        {
            await api.PayCashAsync(_pending.Id);
            InfoMessage = "Uplata je evidentirana.";
        });
    }

    /// <summary>Runs a change, shows what the server says if it refuses, and reloads the screen.</summary>
    private async Task RunAsync(Func<Task> change)
    {
        ErrorMessage = "";
        try { await change(); }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); InfoMessage = ""; }
        await ReloadAsync();
    }
}
