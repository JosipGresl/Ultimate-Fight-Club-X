using UfcX.Client;

namespace Ultimate_Fight_Club_X.Services;

/// <summary>
/// Decides which part of the app is on screen: the login page, the staff app (tabs) or the member home.
/// The root page is replaced, so there is no back button from the app to the login page.
/// </summary>
public class AppNavigator(IServiceProvider services, ApiClient api, UserContext user, PushService push)
{
    /// <summary>The window whose page is replaced. Set by App as soon as the window is created.</summary>
    public Window? Window { get; set; }

    /// <summary>Runs once at start: straight into the app if the saved token is still good.</summary>
    public async Task StartAsync()
    {
        ScanCache.Clear();   // in case the app was closed while a scan was open
        try
        {
            if (!await api.IsSignedInAsync())
            {
                ShowLogin();
                return;
            }

            var overview = await api.GetOverviewAsync();
            ShowHome(overview.Roles);
        }
        catch (Exception)
        {
            // Server off, no network, refused token, unreadable storage: whatever went wrong, the person
            // must end up on a screen they can use, never on the loading page.
            ShowLogin();
        }
    }

    public void ShowHome(IEnumerable<string> roles)
    {
        var list = roles.ToList();
        user.Set(list);
        SetRoot(StaffRoles.IsStaff(list)
            ? new AppShell()
            : new NavigationPage(services.GetRequiredService<MemberTabsPage>()));
        _ = push.RegisterAsync();   // in the background: the app does not wait for it
    }

    /// <summary>
    /// After signing in or changing the password: the app, or first the change of a password that an admin made.
    /// The server refuses everything else until then, so there is no way around this screen.
    /// </summary>
    public void Continue(LoginResponse login)
    {
        if (login.MustChangePassword)
        {
            user.Clear();
            SetRoot(new NavigationPage(services.GetRequiredService<ChangePasswordPage>()));
            return;
        }
        ShowHome(login.User.Roles);
    }

    /// <summary>True while the person is not inside the app yet (the forced change of the password).</summary>
    public bool IsOutsideApp => user.Roles.Count == 0;

    public void ShowLogin()
    {
        ScanCache.Clear();
        user.Clear();
        SetRoot(new NavigationPage(services.GetRequiredService<LoginPage>()));
    }

    public async Task SignOutAsync()
    {
        await push.UnregisterAsync();
        await api.LogoutAsync();
        ShowLogin();
    }

    private void SetRoot(Page page) =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var window = Window ?? Application.Current?.Windows.FirstOrDefault();
            if (window is not null) window.Page = page;
        });
}
