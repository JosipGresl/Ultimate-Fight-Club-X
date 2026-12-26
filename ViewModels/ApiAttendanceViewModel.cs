using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>One member in the attendance list. A tap on the status button moves it to the next status.</summary>
public partial class AttendanceRowItem : ObservableObject
{
    public long MemberId { get; init; }
    public string FullName { get; init; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private string? status;

    public string StatusText => AttendanceTexts.Label(Status);

    public void Cycle() => Status = AttendanceTexts.NextStatus(Status);
}

/// <summary>A training session as shown in the picker.</summary>
public record SessionOption(SessionSummary Session, string Text)
{
    public override string ToString() => Text;
}

/// <summary>The "Dolasci" tab: pick a group and a training, mark who came, save to the API.</summary>
public partial class ApiAttendanceViewModel(ApiClient api, UserContext user) : ObservableObject
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.Local;
    private bool _loadingGroups;
    private long? _editingSessionId;   // set while the form below changes an existing training

    /// <summary>Only an admin manages groups; the server refuses everyone else anyway.</summary>
    public bool CanManageGroups => user.IsAdmin;

    public ObservableCollection<GroupSummary> Groups { get; } = new();
    public ObservableCollection<SessionOption> Sessions { get; } = new();
    public ObservableCollection<AttendanceRowItem> Rows { get; } = new();

    [ObservableProperty] private GroupSummary? selectedGroup;
    [ObservableProperty] private SessionOption? selectedSession;
    [ObservableProperty] private string summaryText = "";
    [ObservableProperty] private string statusMessage = "";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasRows;
    [ObservableProperty] private bool hasNoGroups;
    [ObservableProperty] private bool hasSession;
    [ObservableProperty] private string saveSessionText = "Spremi trening";

    // the form for a new training
    [ObservableProperty] private bool isCreating;
    [ObservableProperty] private DateTime newDate = DateTime.Today;
    [ObservableProperty] private TimeSpan newTime = new(18, 0, 0);
    [ObservableProperty] private string newMinutes = "90";

    partial void OnSelectedGroupChanged(GroupSummary? value)
    {
        if (!_loadingGroups) _ = LoadSessionsAsync();
    }

    partial void OnSelectedSessionChanged(SessionOption? value)
    {
        HasSession = value is not null;
        _ = LoadRowsAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        _loadingGroups = true;
        try
        {
            var groups = await api.GetGroupsAsync();
            var keep = SelectedGroup?.Id;
            Groups.Clear();
            foreach (var g in groups.Where(g => g.IsActive)) Groups.Add(g);
            HasNoGroups = Groups.Count == 0;
            SelectedGroup = Groups.FirstOrDefault(g => g.Id == keep) ?? Groups.FirstOrDefault();
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { _loadingGroups = false; }

        await LoadSessionsAsync();
    }

    private async Task LoadSessionsAsync(long? select = null)
    {
        Sessions.Clear();
        Rows.Clear();
        HasRows = false;
        SummaryText = "";
        StatusMessage = "";
        if (SelectedGroup is null) return;

        try
        {
            var now = DateTimeOffset.UtcNow;
            var list = await api.GetSessionsAsync(SelectedGroup.Id, now.AddDays(-30), now.AddDays(30));
            Sessions.Clear();   // again: another load may have filled the list while this one waited
            foreach (var s in list.OrderByDescending(s => s.StartsAt))
                Sessions.Add(new SessionOption(s, AttendanceTexts.Describe(s, _zone)));

            var pick = select is not null
                ? list.FirstOrDefault(s => s.Id == select)
                : AttendanceTexts.PickDefault(list, now);
            SelectedSession = pick is null ? null : Sessions.First(o => o.Session.Id == pick.Id);
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
    }

    private async Task LoadRowsAsync()
    {
        Rows.Clear();
        HasRows = false;
        StatusMessage = "";
        if (SelectedSession is null) { SummaryText = ""; return; }

        ErrorMessage = "";
        IsBusy = true;
        try
        {
            Fill(await api.GetAttendanceAsync(SelectedSession.Session.Id));
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    private void Fill(IEnumerable<AttendanceRow> rows)
    {
        Rows.Clear();
        foreach (var r in rows)
        {
            var item = new AttendanceRowItem { MemberId = r.MemberId, FullName = r.FullName, Status = r.Status };
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AttendanceRowItem.Status)) UpdateSummary();
            };
            Rows.Add(item);
        }
        HasRows = Rows.Count > 0;
        UpdateSummary();
    }

    private void UpdateSummary() => SummaryText = AttendanceTexts.Summary(Rows.Select(r => r.Status));

    [RelayCommand]
    private void MarkAllPresent()
    {
        foreach (var r in Rows.Where(r => r.Status is null)) r.Status = AttendanceTexts.Present;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedSession is null) return;

        var (entries, error) = AttendanceTexts.BuildEntries(Rows.Select(r => (r.MemberId, r.Status)));
        if (error is not null) { ErrorMessage = error; return; }

        ErrorMessage = "";
        StatusMessage = "";
        IsBusy = true;
        try
        {
            Fill(await api.RecordAttendanceAsync(SelectedSession.Session.Id, entries));
            StatusMessage = "Spremljeno. " + SummaryText;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void ToggleCreate()
    {
        _editingSessionId = null;
        SaveSessionText = "Spremi trening";
        IsCreating = !IsCreating;
    }

    /// <summary>Fills the same form with the chosen training, so that its time can be changed.</summary>
    [RelayCommand]
    private void EditSession()
    {
        if (SelectedSession is null) return;

        var (day, time) = GroupChangeTexts.LocalStart(SelectedSession.Session, _zone);
        NewDate = day;
        NewTime = time;
        NewMinutes = GroupChangeTexts.Minutes(SelectedSession.Session).ToString();
        _editingSessionId = SelectedSession.Session.Id;
        SaveSessionText = "Spremi promjenu";
        IsCreating = true;
    }

    /// <summary>Takes a training out of the schedule. The server refuses it once attendance has been recorded.</summary>
    [RelayCommand]
    private async Task CancelSessionAsync()
    {
        var option = SelectedSession;
        if (option is null) return;

        if (!await Shell.Current.DisplayAlert("Otkaži trening", GroupChangeTexts.CancelSessionConfirm(option.Text), "Otkaži trening", "Odustani"))
            return;

        ErrorMessage = "";
        IsBusy = true;
        try
        {
            await api.CancelSessionAsync(option.Session.Id);
            await LoadSessionsAsync();
            StatusMessage = "Trening je otkazan.";
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task ManageGroupsAsync() => Shell.Current.GoToAsync("apigroups");

    [RelayCommand]
    private async Task CreateSessionAsync()
    {
        if (SelectedGroup is null) return;
        if (!int.TryParse(NewMinutes, out var minutes))
        {
            ErrorMessage = "Trajanje upiši kao broj minuta.";
            return;
        }

        var (start, end, error) = AttendanceTexts.NewSession(DateOnly.FromDateTime(NewDate), NewTime, minutes, _zone);
        if (error is not null) { ErrorMessage = error; return; }

        ErrorMessage = "";
        IsBusy = true;
        try
        {
            long id;
            if (_editingSessionId is { } editing)
            {
                id = (await api.UpdateSessionAsync(editing, start, end)).Id;
                _editingSessionId = null;
                SaveSessionText = "Spremi trening";
            }
            else
            {
                id = (await api.CreateSessionAsync(SelectedGroup.Id, start, end)).Id;
            }
            IsCreating = false;
            await LoadSessionsAsync(id);
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsBusy = false; }
    }
}
