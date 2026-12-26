namespace UfcX.Client;

/// <summary>The access token, when it stops being valid, and the refresh token that gets the next one.</summary>
public record Session(string AccessToken, DateTimeOffset ExpiresAt, string? RefreshToken = null);

/// <summary>
/// Where the token is kept. The phone app keeps it in secure storage; tests keep it in memory.
/// The client itself never decides where a secret is written.
/// </summary>
public interface ITokenStore
{
    Task<Session?> LoadAsync();
    Task SaveAsync(Session session);
    Task ClearAsync();
}

public sealed class InMemoryTokenStore : ITokenStore
{
    private Session? _session;

    public Task<Session?> LoadAsync() => Task.FromResult(_session);

    public Task SaveAsync(Session session)
    {
        _session = session;
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        _session = null;
        return Task.CompletedTask;
    }
}
