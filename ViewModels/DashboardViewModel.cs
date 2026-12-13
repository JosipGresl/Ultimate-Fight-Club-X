using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ultimate_Fight_Club_X.Helpers;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

public class BarItem
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public double Progress { get; init; }
}

public class InactiveItem
{
    public int MemberId { get; init; }
    public string FullName { get; init; } = "";
    public string Group { get; init; } = "";
    public string LastSeenText { get; init; } = "";
}

public partial class DashboardViewModel : ObservableObject
{
    private readonly IMemberRepository _database;
    private readonly AppNavigator _navigator;

    public ObservableCollection<BarItem> RevenueBars { get; } = new();
    public ObservableCollection<BarItem> GroupBars { get; } = new();
    public ObservableCollection<InactiveItem> InactiveMembers { get; } = new();

    [ObservableProperty] private string activeMembersText = "0";
    [ObservableProperty] private string newThisMonthText = "0";
    [ObservableProperty] private string overdueText = "0";
    [ObservableProperty] private string revenueThisMonthText = "0.00 EUR";
    [ObservableProperty] private bool hasInactive;

    public DashboardViewModel(IMemberRepository database, AppNavigator navigator)
    {
        _database = database;
        _navigator = navigator;
    }

    [RelayCommand]
    private Task SignOutAsync() => _navigator.SignOutAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var members = await _database.GetMembersAsync();
        var payments = await _database.GetAllPaymentsAsync();
        var attendance = await _database.GetAllAttendanceAsync();

        var data = DashboardCalculator.Calculate(
            members, payments, attendance, ClubOptions.Groups, DateTime.Today);

        ActiveMembersText = data.ActiveMembers.ToString();
        NewThisMonthText = data.NewThisMonth.ToString();
        OverdueText = data.OverdueOrUnpaid.ToString();
        RevenueThisMonthText = $"{data.RevenueThisMonth:0.00} EUR";

        var maxRevenue = Math.Max(data.RevenueByMonth.Max(x => x.Amount), 1m);
        RevenueBars.Clear();
        foreach (var x in data.RevenueByMonth)
        {
            RevenueBars.Add(new BarItem
            {
                Label = x.Month.ToString("MM.yyyy."),
                Value = $"{x.Amount:0.00} EUR",
                Progress = (double)(x.Amount / maxRevenue)
            });
        }

        var maxAverage = Math.Max(data.Groups.Select(g => g.AveragePerSession).DefaultIfEmpty(0).Max(), 1d);
        GroupBars.Clear();
        foreach (var g in data.Groups)
        {
            GroupBars.Add(new BarItem
            {
                Label = $"{g.Group} ({g.MembersCount} članova)",
                Value = g.Sessions == 0
                    ? "nema podataka"
                    : $"{g.AveragePerSession:0.0} po treningu ({g.Sessions} treninga)",
                Progress = g.AveragePerSession / maxAverage
            });
        }

        InactiveMembers.Clear();
        foreach (var m in data.Inactive)
        {
            InactiveMembers.Add(new InactiveItem
            {
                MemberId = m.MemberId,
                FullName = m.FullName,
                Group = m.Group,
                LastSeenText = m.LastSeen is { } seen
                    ? $"zadnji dolazak {seen:dd.MM.yyyy.}"
                    : "nema evidentiranih dolazaka"
            });
        }
        HasInactive = InactiveMembers.Count > 0;
    }
}