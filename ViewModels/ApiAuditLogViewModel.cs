using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public class AuditRowItem
{
    public string Title { get; init; } = "";
    public string Line { get; init; } = "";
}

/// <summary>The audit log of the club (admin only): who did what and when, newest first, read a page at a time.</summary>
public partial class ApiAuditLogViewModel(ApiClient api) : ObservableObject
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.Local;
    private long? _nextCursor;

    public ObservableCollection<AuditRowItem> Items { get; } = new();

    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool hasMore;
    [ObservableProperty] private bool isEmpty;

    /// <summary>Starts again from the newest entry.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = "";
        IsRefreshing = true;
        try
        {
            var page = await api.GetAuditLogAsync();
            Items.Clear();
            Add(page);
            IsEmpty = Items.Count == 0;
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_nextCursor is not { } cursor || IsRefreshing) return;

        ErrorMessage = "";
        IsRefreshing = true;
        try { Add(await api.GetAuditLogAsync(beforeId: cursor)); }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        finally { IsRefreshing = false; }
    }

    private void Add(List<AuditEntry> page)
    {
        foreach (var entry in page)
            Items.Add(new AuditRowItem { Title = AuditTexts.ActionLabel(entry.Action), Line = AuditTexts.Line(entry, _zone) });

        _nextCursor = AuditTexts.NextCursor(page);
        HasMore = _nextCursor is not null;
    }
}
