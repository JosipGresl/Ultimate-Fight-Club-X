using Android.Gms.Extensions;
using Firebase;
using Firebase.Messaging;

namespace Ultimate_Fight_Club_X;

internal static class DevicePush
{
    public const string Platform = "android";

    public static async Task<string?> GetTokenAsync()
    {
        // Null when the app was built without google-services.json.
        if (FirebaseApp.InitializeApp(global::Android.App.Application.Context) is null) return null;

        if (await Permissions.RequestAsync<Permissions.PostNotifications>() != PermissionStatus.Granted) return null;

        var token = await FirebaseMessaging.Instance.GetToken().AsAsync<Java.Lang.String>();
        return token?.ToString();
    }
}
