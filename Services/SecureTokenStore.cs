using System.Text.Json;
using UfcX.Client;

namespace Ultimate_Fight_Club_X.Services;

/// <summary>
/// Keeps the login token in the phone's secure storage (Android Keystore), not in plain preferences
/// or in the SQLite file. If the storage cannot be read, the person simply has to sign in again.
/// </summary>
public class SecureTokenStore : ITokenStore
{
    internal const string Key = "ufcx_session";

    public async Task<Session?> LoadAsync()
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(Key);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<Session>(json);
        }
        catch (Exception)
        {
            // Storage unreadable (for example after a restore onto another phone): treat as signed out.
            SecureStorage.Default.Remove(Key);
            return null;
        }
    }

    public async Task SaveAsync(Session session) =>
        await SecureStorage.Default.SetAsync(Key, JsonSerializer.Serialize(session));

    public Task ClearAsync()
    {
        SecureStorage.Default.Remove(Key);
        return Task.CompletedTask;
    }
}
