using Foundation;
using UIKit;
using UserNotifications;

namespace Ultimate_Fight_Club_X
{
    [Register("AppDelegate")]
    public class AppDelegate : MauiUIApplicationDelegate
    {
        // Kept in a field: iOS holds only a weak reference to it.
        private static readonly ForegroundNotifications Foreground = new();

        internal static TaskCompletionSource<string?>? TokenRequest;

        protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

        public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
        {
            UNUserNotificationCenter.Current.Delegate = Foreground;
            return base.FinishedLaunching(application, launchOptions);
        }

        [Export("application:didRegisterForRemoteNotificationsWithDeviceToken:")]
        public void Registered(UIApplication application, NSData deviceToken) =>
            TokenRequest?.TrySetResult(Convert.ToHexString(deviceToken.ToArray()));

        [Export("application:didFailToRegisterForRemoteNotificationsWithError:")]
        public void RegistrationFailed(UIApplication application, NSError error) => TokenRequest?.TrySetResult(null);

        /// <summary>Shows a message also while the app is open.</summary>
        private sealed class ForegroundNotifications : UNUserNotificationCenterDelegate
        {
            public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification,
                Action<UNNotificationPresentationOptions> completionHandler) =>
                completionHandler(UNNotificationPresentationOptions.Banner | UNNotificationPresentationOptions.List |
                                  UNNotificationPresentationOptions.Sound);
        }
    }
}
