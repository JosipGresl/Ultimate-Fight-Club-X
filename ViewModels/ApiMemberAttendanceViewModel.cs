using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class AttendanceHistoryRow
{
    public string When { get; init; } = "";
    public string Group { get; init; } = "";
    public string StatusText { get; init; } = "";
    public Color StatusColor { get; init; } = Colors.Gray;
}

/// <summary>One member's recorded trainings, newest first. Who may open it is decided by the server (same rule as the member list).</summary>
public partial class ApiMemberAttendanceViewModel(ApiClient api) : ObservableObject, IQueryAttributable
{
    private long _memberId;
    private readonly TimeZoneInfo _zone = TimeZoneInfo.Local;

    public ObservableCollection<AttendanceHistoryRow> Items { get; } = new();

    [ObservableProperty] private string memberName = "";
    [ObservableProperty] private string summaryText = "";
    [ObservableProperty] private string errorMessage = "";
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
        if (_memberId == 0) return;

        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var member = await api.GetMemberAsync(_memberId);
            var groups = await api.GetMemberGroupsAsync(_memberId);
            var items = await api.GetMemberAttendanceAsync(_memberId);

            // A member who left a group and came back has the group twice; the name is the same.
            var names = groups.GroupBy(g => g.GroupId).ToDictionary(g => g.Key, g => g.First().GroupName);

            MemberName = member.FullName;
            SummaryText = MemberHistoryTexts.Summary(items);

            Items.Clear();
            foreach (var item in items)
                Items.Add(new AttendanceHistoryRow
                {
                    When = MemberHistoryTexts.When(item.StartsAt, _zone),
                    Group = MemberHistoryTexts.GroupName(item.GroupId, names),
                    StatusText = AttendanceTexts.Label(item.Status),
                    StatusColor = ToneColors.For(MemberHistoryTexts.StatusTone(item.Status))
                });
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }
}
