using System.Diagnostics;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.Services;

/// <summary>
/// Gets this phone's push address and hands it to the server. A failure here never stops the app:
/// the person only goes without push messages. DevicePush lives in Platforms/Android and Platforms/iOS.
/// </summary>
public class PushService(ApiClient api)
{
    private const string Key = "push_token";

    public async Task RegisterAsync()
    {
#if ANDROID || (IOS && !MACCATALYST)
        try
        {
            var token = await MainThread.InvokeOnMainThreadAsync(DevicePush.GetTokenAsync);
            if (string.IsNullOrEmpty(token)) return;
            await api.RegisterPushDeviceAsync(token, DevicePush.Platform);
            Preferences.Default.Set(Key, token);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Push registration failed: {ex.Message}");
        }
#else
        await Task.CompletedTask;
#endif
    }

    /// <summary>Call while still signed in, so the next person on this phone does not get these messages.</summary>
    public async Task UnregisterAsync()
    {
        var token = Preferences.Default.Get(Key, "");
        if (token.Length == 0) return;
        try { await api.RemovePushDeviceAsync(token); }
        catch (Exception ex) { Debug.WriteLine($"Push removal failed: {ex.Message}"); }
        Preferences.Default.Remove(Key);
    }
}
