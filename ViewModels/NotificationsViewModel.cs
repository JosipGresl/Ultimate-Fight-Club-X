using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

public partial class NotificationItem : ObservableObject
{
    public long Id { get; init; }
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public string DateText { get; init; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TitleStyle))]
    private bool isUnread;

    /// <summary>Unread notices are bold.</summary>
    public FontAttributes TitleStyle => IsUnread ? FontAttributes.Bold : FontAttributes.None;
}

/// <summary>The "Obavijesti" tab. Tapping a notice marks it as read.</summary>
public partial class NotificationsViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<NotificationItem> Items { get; } = new();

    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private NotificationItem? selected;

    partial void OnSelectedChanged(NotificationItem? value)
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
            var notices = await api.GetNotificationsAsync();

            Items.Clear();
            foreach (var n in notices)
            {
                Items.Add(new NotificationItem
                {
                    Id = n.Id,
                    Title = n.Title,
                    Body = n.Body,
                    DateText = ProfileTexts.Date(DateOnly.FromDateTime(n.CreatedAt.LocalDateTime)),
                    IsUnread = n.ReadAt is null
                });
            }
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

    private async Task OpenAsync(NotificationItem item)
    {
        try
        {
            if (item.IsUnread)
            {
                await api.MarkNotificationReadAsync(item.Id);
                item.IsUnread = false;
            }
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            Selected = null;   // so the same notice can be tapped again
        }
    }
}
