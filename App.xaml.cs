using Microsoft.Extensions.DependencyInjection;
using UfcX.Client;
using Ultimate_Fight_Club_X.Services;

namespace Ultimate_Fight_Club_X
{
    public partial class App : Application
    {
        private readonly IServiceProvider _services;

        public App(IServiceProvider services)
        {
            InitializeComponent();
            _services = services;
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            var navigator = _services.GetRequiredService<AppNavigator>();

            // When the saved login runs out (or the server refuses it), go back to the login page.
            _services.GetRequiredService<ApiClient>().SessionExpired += navigator.ShowLogin;

            // A plain page while the app checks whether the saved login still works.
            var window = new Window(new ContentPage
            {
                Content = new ActivityIndicator { IsRunning = true, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center }
            });
            window.Resumed += (_, _) => ScanCache.Clear();   // back from the viewer: the scan is not needed any more
            navigator.Window = window;
            _ = navigator.StartAsync();
            return window;
        }
    }
}