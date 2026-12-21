using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class InactiveRowItem
{
    public long MemberId { get; init; }
    public string FullName { get; init; } = "";
    public string Groups { get; init; } = "";
    public string LastSeenText { get; init; } = "";
}

/// <summary>The "Pregled" tab: the figures of the club from one API call. A trainer gets no revenue.</summary>
public partial class ApiDashboardViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<BarInfo> RevenueBars { get; } = new();
    public ObservableCollection<BarInfo> GroupBars { get; } = new();
    public ObservableCollection<InactiveRowItem> InactiveMembers { get; } = new();

    /// <summary>"Pregled kluba · 21.12.2026."</summary>
    public string TodayText => $"Pregled kluba · {ProfileTexts.Date(DateOnly.FromDateTime(DateTime.Today))}";

    [ObservableProperty] private string activeMembersText = "0";
    [ObservableProperty] private string newThisMonthText = "0";
    [ObservableProperty] private string overdueText = "0";
    [ObservableProperty] private string revenueThisMonthText = "";
    [ObservableProperty] private bool showRevenue;
    [ObservableProperty] private bool hasInactive;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;

    [RelayCommand]
    private Task OpenMemberAsync(InactiveRowItem? item) =>
        item is null ? Task.CompletedTask : Shell.Current.GoToAsync($"apimember?memberId={item.MemberId}");

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var data = await api.GetDashboardAsync();

            ActiveMembersText = data.ActiveMembers.ToString();
            NewThisMonthText = data.NewThisMonth.ToString();
            OverdueText = DashboardTexts.FeeProblems(data).ToString();

            ShowRevenue = data.RevenueThisMonth is not null;
            RevenueThisMonthText = data.RevenueThisMonth is { } revenue ? ProfileTexts.Money(revenue, data.Currency) : "";

            Replace(RevenueBars, data.RevenueByMonth is null ? [] : DashboardTexts.RevenueBars(data.RevenueByMonth, data.Currency));
            Replace(GroupBars, DashboardTexts.GroupBars(data.Groups));

            InactiveMembers.Clear();
            foreach (var m in data.Inactive)
                InactiveMembers.Add(new InactiveRowItem
                {
                    MemberId = m.MemberId,
                    FullName = m.FullName,
                    Groups = m.Groups,
                    LastSeenText = DashboardTexts.InactiveLine(m)
                });
            HasInactive = InactiveMembers.Count > 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items) target.Add(item);
    }
}
