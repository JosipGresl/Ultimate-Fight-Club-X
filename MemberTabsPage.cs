namespace Ultimate_Fight_Club_X;

/// <summary>What a member or guardian sees after signing in: profile, notices and competitions.</summary>
public class MemberTabsPage : TabbedPage
{
    public MemberTabsPage(MemberHomePage profile, NotificationsPage notifications, CompetitionsPage competitions)
    {
        Title = "Ultimate Fight Club X";
        Children.Add(profile);
        Children.Add(notifications);
        Children.Add(competitions);
    }
}
