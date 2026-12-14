using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>One member (the person, or a child for a guardian) as the profile screen shows them.</summary>
public class MemberCardItem
{
    public string FullName { get; init; } = "";
    public string RoleText { get; init; } = "";
    public string GroupsText { get; init; } = "";
    public string MembershipText { get; init; } = "";
    public Color MembershipColor { get; init; } = ToneColors.For(Tone.Neutral);
    public string MedicalText { get; init; } = "";
    public Color MedicalColor { get; init; } = ToneColors.For(Tone.Neutral);
    public string ConsentText { get; init; } = "";
    public Color ConsentColor { get; init; } = ToneColors.For(Tone.Neutral);
}

/// <summary>The "Profil" tab: who is signed in, and for each linked member the membership, medical exam and consent.</summary>
public partial class MemberHomeViewModel(ApiClient api, AppNavigator navigator) : ObservableObject
{
    public ObservableCollection<MemberCardItem> Members { get; } = new();

    [ObservableProperty] private string greeting = "";
    [ObservableProperty] private string unreadText = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var overview = await api.GetOverviewAsync();

            Greeting = $"Bok, {overview.DisplayName}!";
            UnreadText = overview.UnreadNotifications > 0
                ? $"Nepročitanih obavijesti: {overview.UnreadNotifications}"
                : "";

            Members.Clear();
            foreach (var m in overview.Members)
            {
                var membership = ProfileTexts.Membership(m.Membership);
                var medical = ProfileTexts.Medical(m.Medical);
                var consent = ProfileTexts.Consent(m.Consent);

                Members.Add(new MemberCardItem
                {
                    FullName = m.FullName,
                    RoleText = m.AccessAs == "guardian" ? "Pristup kao skrbnik" : "",
                    GroupsText = m.Groups.Count == 0 ? "Nije u nijednoj grupi" : "Grupe: " + string.Join(", ", m.Groups),
                    MembershipText = membership.Text,
                    MembershipColor = ToneColors.For(membership.Tone),
                    MedicalText = medical.Text,
                    MedicalColor = ToneColors.For(medical.Tone),
                    ConsentText = consent.Text,
                    ConsentColor = ToneColors.For(consent.Tone)
                });
            }

            if (Members.Count == 0)
                ErrorMessage = "Račun nije povezan ni s jednim članom. Obrati se treneru.";
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;   // an expired session is handled app-wide and shows the login page
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private Task SignOutAsync() => navigator.SignOutAsync();
}
