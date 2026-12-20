using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class AccountRowItem
{
    public AccountInfo Account { get; init; } = null!;
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string StatusText { get; init; } = "";
    public Color StatusColor { get; init; } = Colors.Gray;
}

/// <summary>The accounts of the club (admin only): new password for someone who lost theirs, deactivate and activate.</summary>
public partial class ApiAccountsViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<AccountRowItem> Items { get; } = new();

    [ObservableProperty] private string summaryText = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private AccountRowItem? selected;

    partial void OnSelectedChanged(AccountRowItem? value)
    {
        if (value is not null) _ = ActAsync(value);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var accounts = await api.GetAccountsAsync();

            Items.Clear();
            foreach (var account in accounts)
                Items.Add(new AccountRowItem
                {
                    Account = account,
                    Title = AccountTexts.Title(account),
                    Subtitle = AccountTexts.Subtitle(account),
                    StatusText = AccountTexts.StatusText(account),
                    StatusColor = ToneColors.For(AccountTexts.StatusTone(account))
                });
            SummaryText = AccountTexts.AccountsSummary(accounts);
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    private async Task ActAsync(AccountRowItem row)
    {
        try
        {
            var account = row.Account;
            var actions = AccountTexts.Actions(account);
            if (actions.Count == 0)
            {
                await Shell.Current.DisplayAlert(row.Title,
                    "Vlastiti račun i račune administratora ne mijenjaš ovdje (svoju lozinku mijenjaš u Pregledu).", "U redu");
                return;
            }

            var picked = await Shell.Current.DisplayActionSheet(row.Title, "Odustani", null, actions.ToArray());
            ErrorMessage = "";
            switch (picked)
            {
                case AccountTexts.ActionReset:
                    if (await Shell.Current.DisplayAlert("Nova lozinka", AccountTexts.ResetConfirm(account), "Napravi", "Odustani"))
                        await ResetAsync(account);
                    break;
                case AccountTexts.ActionDeactivate:
                    if (await Shell.Current.DisplayAlert("Deaktivacija", AccountTexts.DeactivateConfirm(account), "Deaktiviraj", "Odustani"))
                    {
                        await api.DeactivateAccountAsync(account.Id);
                        await LoadAsync();
                    }
                    break;
                case AccountTexts.ActionActivate:
                    await api.ActivateAccountAsync(account.Id);
                    await LoadAsync();
                    break;
            }
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { Selected = null; }   // so the same row can be tapped again
    }

    private async Task ResetAsync(AccountInfo account)
    {
        var result = await api.ResetPasswordAsync(account.Id);
        var copy = await Shell.Current.DisplayAlert("Nova lozinka", AccountTexts.ResetResult(account, result.TemporaryPassword), "Kopiraj", "Zatvori");
        if (copy) await Clipboard.Default.SetTextAsync(result.TemporaryPassword);
    }
}
