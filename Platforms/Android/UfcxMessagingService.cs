using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Firebase.Messaging;

namespace Ultimate_Fight_Club_X;

/// <summary>
/// While the app is closed or in the background Android shows the message by itself.
/// This is only for a message that arrives while the app is open.
/// </summary>
[Service(Exported = false)]
[IntentFilter(new[] { "com.google.firebase.MESSAGING_EVENT" })]
public class UfcxMessagingService : FirebaseMessagingService
{
    public const string Channel = "ufcx";

    public override void OnMessageReceived(RemoteMessage message)
    {
        var content = message.GetNotification();
        if (content is null) return;

        var open = new Intent(this, typeof(MainActivity));
        open.AddFlags(ActivityFlags.SingleTop);

        var builder = new NotificationCompat.Builder(this, Channel);
        builder.SetSmallIcon(ApplicationInfo!.Icon);
        builder.SetContentTitle(content.Title);
        builder.SetContentText(content.Body);
        builder.SetAutoCancel(true);
        builder.SetContentIntent(PendingIntent.GetActivity(this, 0, open, PendingIntentFlags.Immutable));

        NotificationManagerCompat.From(this)!.Notify(Environment.TickCount, builder.Build()!);
    }
}
