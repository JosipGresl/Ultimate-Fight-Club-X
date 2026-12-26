using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public class MemberGroupItem
{
    public long GroupId { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public bool IsOpen { get; init; }
    /// <summary>Only an admin takes a member out of a group, and only from a group they are still in.</summary>
    public bool CanLeave { get; init; }
}

public class MemberAccountItem
{
    public MemberAccountInfo Account { get; init; } = null!;
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
}

/// <summary>One member, with the groups they are in. Admins can edit, end the membership and change groups.</summary>
public partial class ApiMemberDetailViewModel(ApiClient api, UserContext user, ServerSettings server) : ObservableObject, IQueryAttributable
{
    private long _memberId;
    private int? _age;
    private string _inviteMessage = "";
    private string _inviteInfo = "";

    public ObservableCollection<MemberGroupItem> Groups { get; } = new();

    /// <summary>The accounts that can see this member (filled in only for an admin).</summary>
    public ObservableCollection<MemberAccountItem> Accounts { get; } = new();

    [ObservableProperty] private string fullName = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private Color statusColor = Colors.Gray;
    [ObservableProperty] private string categoryText = "";
    [ObservableProperty] private string dateOfBirthText = "";
    [ObservableProperty] private string oibText = "";
    [ObservableProperty] private bool noGroups;
    [ObservableProperty] private bool hasAccounts;
    [ObservableProperty] private bool canEdit;
    [ObservableProperty] private bool canEnd;
    [ObservableProperty] private bool canRejoin;
    [ObservableProperty] private bool canAnonymize;
    [ObservableProperty] private bool canAddToGroup;
    [ObservableProperty] private bool canInvite;
    [ObservableProperty] private bool hasInvite;
    [ObservableProperty] private string inviteInfoText = "";
    [ObservableProperty] private string inviteCode = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;

    private List<MemberGroupInfo> _groups = [];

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
            _groups = await api.GetMemberGroupsAsync(_memberId);

            FullName = member.FullName;
            CategoryText = string.IsNullOrWhiteSpace(member.MembershipCategory) ? "—" : member.MembershipCategory;
            DateOfBirthText = member.DateOfBirth is { } dob ? ProfileTexts.Date(dob) : "—";
            OibText = MemberRules.MaskOib(member.Oib);
            StatusText = MemberRules.Standing(member.JoinedOn, member.LeftOn);
            StatusColor = member.LeftOn is null ? ToneColors.For(Tone.Good) : ToneColors.For(Tone.Neutral);

            var active = member.LeftOn is null;
            CanEdit = user.IsAdmin && !member.IsAnonymized;
            CanAnonymize = MemberRules.CanAnonymize(user.IsAdmin, member);
            CanEnd = user.IsAdmin && active;
            CanAddToGroup = user.IsAdmin && active;
            CanRejoin = MemberHistoryTexts.CanRejoin(user.IsAdmin, member.LeftOn) && !member.IsAnonymized;
            CanInvite = active;   // admin and trainer may invite; the server checks which members a trainer may see
            _age = MemberRules.Age(member.DateOfBirth, DateOnly.FromDateTime(DateTime.Today));

            Groups.Clear();
            foreach (var g in _groups)
            {
                var open = g.LeftOn is null;
                Groups.Add(new MemberGroupItem
                {
                    GroupId = g.GroupId,
                    Title = g.GroupName,
                    Detail = open
                        ? $"{g.SportName} · od {ProfileTexts.Date(g.JoinedOn)}"
                        : $"{g.SportName} · {ProfileTexts.Date(g.JoinedOn)} – {ProfileTexts.Date(g.LeftOn!.Value)}",
                    IsOpen = open,
                    CanLeave = user.IsAdmin && open
                });
            }
            NoGroups = Groups.Count == 0;

            // Ask first, then fill: the screen can load twice at once, and an await between Clear and Add doubles the rows.
            var accounts = user.IsAdmin ? await api.GetMemberAccountsAsync(_memberId) : [];
            Accounts.Clear();
            foreach (var account in accounts)
                Accounts.Add(new MemberAccountItem
                {
                    Account = account,
                    Title = account.DisplayName,
                    Detail = MemberAccountTexts.Details(account)
                });
            HasAccounts = Accounts.Count > 0;
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private Task EditAsync() => Shell.Current.GoToAsync($"apimemberform?memberId={_memberId}");

    // ----- inviting the member (or a guardian) into the app ------------------------------------

    [RelayCommand]
    private async Task InviteAsync()
    {
        ErrorMessage = "";

        var roles = InvitationTexts.RolesFor(_age);
        var role = roles[0];
        if (roles.Count > 1)
        {
            var labels = roles.Select(InvitationTexts.RoleLabel).ToArray();
            var picked = await Shell.Current.DisplayActionSheet("Tko se poziva?", "Odustani", null, labels);
            var index = Array.IndexOf(labels, picked);
            if (index < 0) return;
            role = roles[index];
        }

        var email = await Shell.Current.DisplayPromptAsync(
            "Pozovi u aplikaciju", $"E-pošta ({InvitationTexts.RoleLabel(role).ToLower()}):",
            "Napravi pozivnicu", "Odustani", "ime@primjer.hr", 200, Keyboard.Email);
        if (email is null) return;   // cancelled

        var problem = InvitationTexts.ValidateEmail(email);
        if (problem is not null) { ErrorMessage = problem; return; }

        try
        {
            var created = await api.InviteAsync(email, role, _memberId);
            if (created.Token is null)
            {
                HideInvite();   // a code from an earlier invitation must not stay on screen
                await Shell.Current.DisplayAlert("Čeka odobrenje", InvitationTexts.WaitsForApproval(email), "U redu");
                return;
            }

            InviteCode = created.Token;
            _inviteMessage = InvitationTexts.ShareMessage(server.ForInvitation, created.Token, created.ExpiresAt, TimeZoneInfo.Local);
            _inviteInfo = $"Pozivnica za {email.Trim()} vrijedi do {InvitationTexts.ExpiresText(created.ExpiresAt, TimeZoneInfo.Local)}. " +
                          (created.EmailSent
                              ? "Kod je poslan na tu e-poštu."
                              : "Kod se prikazuje samo sada: pošalji ga odmah osobi kojoj je namijenjen.");
            InviteInfoText = _inviteInfo;
            HasInvite = true;
        }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
    }

    [RelayCommand]
    private async Task ShareInviteAsync()
    {
        if (_inviteMessage.Length == 0) return;
        await Share.Default.RequestAsync(new ShareTextRequest { Title = "Pozivnica", Text = _inviteMessage });
    }

    [RelayCommand]
    private async Task CopyInviteAsync()
    {
        if (_inviteMessage.Length == 0) return;
        await Clipboard.Default.SetTextAsync(_inviteMessage);
        InviteInfoText = _inviteInfo + " Poruka je kopirana.";
    }

    [RelayCommand]
    private void HideInvite()
    {
        HasInvite = false;
        InviteCode = "";
        InviteInfoText = "";
        _inviteMessage = "";
        _inviteInfo = "";
    }

    [RelayCommand]
    private Task OpenAttendanceAsync() => Shell.Current.GoToAsync($"apimemberattendance?memberId={_memberId}");

    [RelayCommand]
    private async Task RejoinAsync()
    {
        var confirm = await Shell.Current.DisplayAlert(
            "Vrati člana", MemberHistoryTexts.RejoinConfirm(FullName), "Da", "Odustani");
        if (!confirm) return;

        await RunAsync(() => api.RejoinMemberAsync(_memberId));
    }

    [RelayCommand]
    private Task OpenDocumentsAsync() => Shell.Current.GoToAsync($"apimemberdocuments?memberId={_memberId}");

    [RelayCommand]
    private async Task EndMembershipAsync()
    {
        var confirm = await Shell.Current.DisplayAlert(
            "Završi članstvo",
            $"Označiti da {FullName} više nije član? Povijest ostaje sačuvana, izlazi iz svih grupa, a povezani računi gube pristup.",
            "Da", "Odustani");
        if (!confirm) return;

        await RunAsync(() => api.EndMembershipAsync(_memberId));
    }

    /// <summary>Asks twice (a warning, then the name typed by hand), because this cannot be undone.</summary>
    [RelayCommand]
    private async Task AnonymizeAsync()
    {
        if (!await Shell.Current.DisplayAlert("Obriši osobne podatke", MemberRules.AnonymizeWarning(FullName), "Nastavi", "Odustani")) return;

        var typed = await Shell.Current.DisplayPromptAsync("Potvrda", $"Za potvrdu upiši ime člana: {FullName}", "Obriši", "Odustani");
        if (typed is null) return;
        if (!MemberRules.ConfirmsName(typed, FullName))
        {
            ErrorMessage = "Ime se ne podudara. Ništa nije obrisano.";
            return;
        }

        await RunAsync(() => api.AnonymizeMemberAsync(_memberId));
    }

    [RelayCommand]
    private async Task AddToGroupAsync()
    {
        ErrorMessage = "";
        List<GroupSummary> groups;
        try { groups = await api.GetGroupsAsync(); }
        catch (ApiException ex) { ErrorMessage = ex.Message; return; }

        var already = _groups.Where(g => g.LeftOn is null).Select(g => g.GroupId).ToHashSet();
        var choices = groups.Where(g => g.IsActive && !already.Contains(g.Id)).ToList();
        if (choices.Count == 0)
        {
            ErrorMessage = "Nema grupe u koju se član može dodati.";
            return;
        }

        var labels = choices.Select(g => $"{g.Name} ({g.SportName})").ToArray();
        var picked = await Shell.Current.DisplayActionSheet("Dodaj u grupu", "Odustani", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return;

        await RunAsync(() => api.JoinGroupAsync(choices[index].Id, _memberId));
    }

    [RelayCommand]
    private async Task LeaveGroupAsync(MemberGroupItem? item)
    {
        if (item is null) return;

        var confirm = await Shell.Current.DisplayAlert(
            "Izlazak iz grupe",
            $"Maknuti {FullName} iz grupe {item.Title}?",
            "Da", "Odustani");
        if (!confirm) return;

        await RunAsync(() => api.LeaveGroupAsync(item.GroupId, _memberId));
    }

    [RelayCommand]
    private async Task RemoveAccountAsync(MemberAccountItem? item)
    {
        if (item is null) return;
        if (!await Shell.Current.DisplayAlert("Ukloni pristup",
                MemberAccountTexts.RemoveConfirm(item.Account, FullName), "Ukloni", "Odustani")) return;

        await RunAsync(() => api.RemoveMemberAccountAsync(_memberId, item.Account.UserId));
    }

    /// <summary>Runs a change, shows what the server says if it refuses, and reloads the screen.</summary>
    private async Task RunAsync(Func<Task> change)
    {
        ErrorMessage = "";
        try { await change(); }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        await ReloadAsync();
    }
}
