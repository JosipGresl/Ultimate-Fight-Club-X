using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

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

/// <summary>
/// The invitations that were sent: who is still waiting, taking one back, and (admin) approving what a trainer asked for.
/// An admin sees all of them, a trainer their own.
/// </summary>
public partial class ApiInvitationsViewModel(ApiClient api, UserContext user, ServerSettings server) : ObservableObject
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
        if (value is not null) _ = OpenAsync(value);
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

    private async Task OpenAsync(InvitationRowItem row)
    {
        try
        {
            if (AccountTexts.CanApprove(user.IsAdmin, row.Invitation))
            {
                var choice = await Shell.Current.DisplayActionSheet(row.Title, "Odustani", null, ApproveAction, RejectAction);
                if (choice == ApproveAction) { await ApproveAsync(row); return; }
                if (choice != RejectAction) return;
            }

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

    private const string ApproveAction = "Odobri i pošalji kod";
    private const string RejectAction = "Odbij";

    /// <summary>Approves and hands the code to the phone's share sheet. The code cannot be shown again later.</summary>
    private async Task ApproveAsync(InvitationRowItem row)
    {
        if (!await Shell.Current.DisplayAlert("Odobriti pozivnicu", AccountTexts.ApproveConfirm(row.Invitation), "Odobri", "Odustani"))
            return;

        ErrorMessage = "";
        var approved = await api.ApproveInvitationAsync(row.Invitation.Id);
        var message = InvitationTexts.ShareMessage(server.ForInvitation, approved.Token ?? "", approved.ExpiresAt, TimeZoneInfo.Local);
        await Clipboard.Default.SetTextAsync(message);   // a copy, in case the share sheet is closed by mistake
        await LoadAsync();
        await Shell.Current.DisplayAlert("Pozivnica je odobrena",
            approved.EmailSent
                ? $"Kod je poslan na {row.Invitation.Email}. Poruka je i kopirana, ako je želiš poslati i sam."
                : $"Poruka s kodom je kopirana. Pošalji je na {row.Invitation.Email}. Kod se ne može ponovno prikazati.",
            approved.EmailSent ? "U redu" : "Pošalji");
        if (!approved.EmailSent)
            await Share.Default.RequestAsync(new ShareTextRequest { Title = "Pozivnica", Text = message });
    }
}
