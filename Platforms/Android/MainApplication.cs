using Android.App;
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

        protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
    }
}
