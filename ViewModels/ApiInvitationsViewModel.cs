using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class InvitationRowItem
{
    public InvitationInfo Invitation { get; init; } = null!;
    public string Title { get; init; } = "";
    public string Details { get; init; } = "";
    public bool HasDetails => Details.Length > 0;
    public string StateText { get; init; } = "";
    public Color StateColor { get; init; } = Colors.Gray;
}

/// <summary>The invitations that were sent: who is still waiting, and taking one back. An admin sees all of them, a trainer their own.</summary>
public partial class ApiInvitationsViewModel(ApiClient api) : ObservableObject
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.Local;

    public ObservableCollection<InvitationRowItem> Items { get; } = new();

    [ObservableProperty] private bool showClosed;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private InvitationRowItem? selected;

    partial void OnShowClosedChanged(bool value) => _ = LoadAsync();

    partial void OnSelectedChanged(InvitationRowItem? value)
    {
        if (value is not null) _ = RevokeAsync(value);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var invitations = await api.GetInvitationsAsync(ShowClosed);

            Items.Clear();
            foreach (var invitation in invitations)
                Items.Add(new InvitationRowItem
                {
                    Invitation = invitation,
                    Title = AccountTexts.InvitationTitle(invitation),
                    Details = AccountTexts.InvitationDetails(invitation),
                    StateText = AccountTexts.InvitationState(invitation, _zone),
                    StateColor = ToneColors.For(AccountTexts.InvitationTone(invitation))
                });
            IsEmpty = Items.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    private async Task RevokeAsync(InvitationRowItem row)
    {
        try
        {
            if (!AccountTexts.CanRevoke(row.Invitation))
            {
                await Shell.Current.DisplayAlert(row.Title, "Pozivnica je već iskorištena pa se ne može povući.", "U redu");
                return;
            }

            if (!await Shell.Current.DisplayAlert("Povući pozivnicu", AccountTexts.RevokeConfirm(row.Invitation), "Povuci", "Odustani"))
                return;

            ErrorMessage = "";
            await api.RevokeInvitationAsync(row.Invitation.Id);
            await LoadAsync();
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { Selected = null; }   // so the same row can be tapped again
    }
}
