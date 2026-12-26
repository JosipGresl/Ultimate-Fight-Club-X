using Android.App;
using Android.Content;
using Android.Runtime;

namespace Ultimate_Fight_Club_X
{
#if DEBUG
    // Only for testing against a PC on the home network over plain http. A release build refuses it.
    [Application(UsesCleartextTraffic = true)]
#else
    [Application]
#endif
    public class MainApplication : MauiApplication
    {
        public MainApplication(IntPtr handle, JniHandleOwnership ownership)
            : base(handle, ownership)
        {
        }

        public override void OnCreate()
        {
            base.OnCreate();
            // Android 8+ shows a notification only through a channel.
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                var manager = (NotificationManager)GetSystemService(Context.NotificationService)!;
                manager.CreateNotificationChannel(new NotificationChannel(
                    UfcxMessagingService.Channel, "Obavijesti kluba", NotificationImportance.High));
            }
        }

        protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
    }
}
