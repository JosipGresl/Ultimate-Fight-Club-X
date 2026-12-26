using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public class GroupRowItem
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public bool IsInactive { get; init; }
}

/// <summary>The list of groups with "new sport" and "new group". Reached by an admin from the Dolasci tab.</summary>
public partial class ApiGroupsViewModel(ApiClient api, ServerSettings server) : ObservableObject
{
    private string _inviteMessage = "";
    private string _inviteInfo = "";

    public ObservableCollection<GroupRowItem> Groups { get; } = new();

    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private GroupRowItem? selected;
    [ObservableProperty] private bool hasInvite;
    [ObservableProperty] private string inviteInfoText = "";
    [ObservableProperty] private string inviteCode = "";

    partial void OnSelectedChanged(GroupRowItem? value)
    {
        if (value is not null) _ = OpenAsync(value);
    }

    private async Task OpenAsync(GroupRowItem item)
    {
        try { await Shell.Current.GoToAsync($"apigroup?groupId={item.Id}"); }
        finally { Selected = null; }   // so the same row can be tapped again
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var groups = GroupTexts.Sort(await api.GetGroupsAsync());
            Groups.Clear();
            foreach (var g in groups)
                Groups.Add(new GroupRowItem { Id = g.Id, Name = g.Name, Subtitle = GroupTexts.Subtitle(g), IsInactive = !g.IsActive });
            IsEmpty = Groups.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    // ----- inviting a new trainer (the screen is reached by an admin only) --------------------------

    [RelayCommand]
    private async Task InviteTrainerAsync()
    {
        ErrorMessage = "";
        var email = await Shell.Current.DisplayPromptAsync(
            "Pozovi trenera", "E-pošta trenera:", "Napravi pozivnicu", "Odustani", "ime@primjer.hr", 200, Keyboard.Email);
        if (email is null) return;   // cancelled

        var problem = InvitationTexts.ValidateEmail(email);
        if (problem is not null) { ErrorMessage = problem; return; }

        try
        {
            var created = await api.InviteTrainerAsync(email);
            InviteCode = created.Token ?? "";   // only an admin invites trainers, so the code is always here
            _inviteMessage = InvitationTexts.ShareMessage(server.ForInvitation, InviteCode, created.ExpiresAt, TimeZoneInfo.Local);
            _inviteInfo = $"Pozivnica za {email.Trim()} vrijedi do {InvitationTexts.ExpiresText(created.ExpiresAt, TimeZoneInfo.Local)}. " +
                          (created.EmailSent
                              ? "Kod je poslan na tu e-poštu. "
                              : "Kod se prikazuje samo sada: pošalji ga odmah osobi kojoj je namijenjen. ") +
                          "Kad se trener prijavi, dodaj ga u grupu (grupa → Dodaj trenera).";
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
    private async Task NewSportAsync()
    {
        ErrorMessage = "";
        var name = await Shell.Current.DisplayPromptAsync("Novi sport", "Naziv sporta", "Spremi", "Odustani", maxLength: GroupTexts.MaxNameLength);
        if (name is null) return;   // cancelled

        var error = GroupTexts.ValidateName(name);
        if (error is not null) { ErrorMessage = error; return; }

        try { await api.CreateSportAsync(name.Trim()); }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
    }

    /// <summary>Pick a sport, then rename it or switch it off or on.</summary>
    [RelayCommand]
    private async Task ManageSportsAsync()
    {
        ErrorMessage = "";
        try
        {
            var sports = GroupChangeTexts.SortSports(await api.GetSportsAsync());
            if (sports.Count == 0)
            {
                ErrorMessage = "Još nema sportova (gumb \"Novi sport\").";
                return;
            }

            var labels = sports.Select(GroupChangeTexts.SportLine).ToArray();
            var picked = await Shell.Current.DisplayActionSheet("Sportovi", "Zatvori", null, labels);
            var index = Array.IndexOf(labels, picked);
            if (index < 0) return;
            var sport = sports[index];

            var action = await Shell.Current.DisplayActionSheet(sport.Name, "Odustani", null, GroupChangeTexts.Actions(sport.IsActive));
            switch (action)
            {
                case GroupChangeTexts.ActionRename:
                    var name = await Shell.Current.DisplayPromptAsync(
                        "Preimenuj sport", "Naziv sporta", "Spremi", "Odustani", initialValue: sport.Name, maxLength: GroupTexts.MaxNameLength);
                    if (name is null) return;
                    var error = GroupTexts.ValidateName(name);
                    if (error is not null) { ErrorMessage = error; return; }
                    await api.UpdateSportAsync(sport.Id, name.Trim(), sport.IsActive);
                    break;
                case GroupChangeTexts.ActionDeactivate:
                    if (!await Shell.Current.DisplayAlert("Deaktivacija sporta", GroupChangeTexts.DeactivateSportConfirm(sport.Name), "Deaktiviraj", "Odustani"))
                        return;
                    await api.UpdateSportAsync(sport.Id, sport.Name, false);
                    break;
                case GroupChangeTexts.ActionActivate:
                    await api.UpdateSportAsync(sport.Id, sport.Name, true);
                    break;
                default:
                    return;
            }
            await LoadAsync();   // the groups show the name of their sport
        }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
    }

    [RelayCommand]
    private async Task NewGroupAsync()
    {
        ErrorMessage = "";
        List<SportInfo> sports;
        try { sports = (await api.GetSportsAsync()).Where(s => s.IsActive).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (ApiException ex) { ErrorMessage = ex.Message; return; }

        if (sports.Count == 0)
        {
            ErrorMessage = "Prvo dodaj sport (gumb \"Novi sport\").";
            return;
        }

        var labels = sports.Select(s => s.Name).ToArray();
        var picked = await Shell.Current.DisplayActionSheet("Sport nove grupe", "Odustani", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return;

        var name = await Shell.Current.DisplayPromptAsync("Nova grupa", "Naziv grupe", "Spremi", "Odustani", maxLength: GroupTexts.MaxNameLength);
        if (name is null) return;

        var error = GroupTexts.ValidateName(name);
        if (error is not null) { ErrorMessage = error; return; }

        try
        {
            await api.CreateGroupAsync(sports[index].Id, name.Trim());
            await LoadAsync();
        }
        catch (ApiException ex) { ErrorMessage = MemberRules.Describe(ex); }
    }
}
