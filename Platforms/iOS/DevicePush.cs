using UIKit;
using UserNotifications;

namespace Ultimate_Fight_Club_X;

internal static class DevicePush
{
    public const string Platform = "ios";

    public static async Task<string?> GetTokenAsync()
    {
        var (allowed, _) = await UNUserNotificationCenter.Current.RequestAuthorizationAsync(
            UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound);
        if (!allowed) return null;

        // Apple answers through AppDelegate.
        var request = new TaskCompletionSource<string?>();
        AppDelegate.TokenRequest = request;
        UIApplication.SharedApplication.RegisterForRemoteNotifications();

        var first = await Task.WhenAny(request.Task, Task.Delay(TimeSpan.FromSeconds(20)));
        return first == request.Task ? await request.Task : null;
    }
}
