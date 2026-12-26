using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace UfcX.Client;

/// <summary>
/// The one place that talks to the server: it adds the token to every call, turns failures into
/// <see cref="ApiException"/> with a readable message, and announces when the sign-in has run out.
/// </summary>
public class ApiClient(HttpClient http, ITokenStore tokens, TimeProvider? time = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Raised when the server refuses the token or it has expired; the app then shows the sign-in screen.</summary>
    public event Action? SessionExpired;

    // ----- signing in -----------------------------------------------------------------------

    public async Task<LoginResponse> LoginAsync(string email, string password, long? clubId = null, CancellationToken ct = default)
    {
        var response = await SendAsync<LoginResponse>(
            HttpMethod.Post, "api/auth/login", new LoginRequest(email.Trim(), password, clubId), authorize: false, ct);
        await KeepAsync(response);
        return response;
    }

    private Task KeepAsync(LoginResponse response) =>
        tokens.SaveAsync(new Session(response.AccessToken, response.ExpiresAt, response.RefreshToken));

    /// <summary>
    /// Anyone who is signed in changes their own password. A wrong current password comes back as a 400 on
    /// "currentPassword". Every other phone is signed out; this one gets new tokens and stays signed in.
    /// </summary>
    public async Task<LoginResponse> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var response = await SendAsync<LoginResponse>(
            HttpMethod.Post, "api/me/password", new ChangePasswordRequest(currentPassword, newPassword), true, ct);
        await KeepAsync(response);
        return response;
    }

    /// <summary>Forgets the tokens. The server is told too, but signing out also works without a connection.</summary>
    public async Task LogoutAsync()
    {
        var session = await tokens.LoadAsync();
        await tokens.ClearAsync();
        if (session?.RefreshToken is not { Length: > 0 } refresh) return;
        try { await SendAsync(HttpMethod.Post, "api/auth/logout", new RefreshRequest(refresh), false, CancellationToken.None); }
        catch (ApiException) { }   // the refresh token then simply runs out
    }

    /// <summary>True when there is a token that has not expired yet, or one that can be renewed.</summary>
    public async Task<bool> IsSignedInAsync()
    {
        var session = await tokens.LoadAsync();
        return session is not null && (session.ExpiresAt > _time.GetUtcNow() || !string.IsNullOrEmpty(session.RefreshToken));
    }

    // ----- what the app asks for -----------------------------------------------------------

    public Task<MeResponse> GetMeAsync(CancellationToken ct = default) =>
        SendAsync<MeResponse>(HttpMethod.Get, "api/me", null, true, ct);

    public Task<OverviewResponse> GetOverviewAsync(CancellationToken ct = default) =>
        SendAsync<OverviewResponse>(HttpMethod.Get, "api/me/overview", null, true, ct);

    public Task<List<NotificationInfo>> GetNotificationsAsync(bool unreadOnly = false, CancellationToken ct = default) =>
        SendAsync<List<NotificationInfo>>(HttpMethod.Get, unreadOnly ? "api/notifications?unreadOnly=true" : "api/notifications", null, true, ct);

    public Task MarkNotificationReadAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"api/notifications/{id}/read", null, true, ct);

    // ----- the building blocks later screens use ---------------------------------------------

    public Task<T> GetAsync<T>(string path, CancellationToken ct = default) =>
        SendAsync<T>(HttpMethod.Get, path, null, true, ct);

    public Task<T> PostAsync<T>(string path, object? body, CancellationToken ct = default) =>
        SendAsync<T>(HttpMethod.Post, path, body, true, ct);

    /// <summary>For the few calls made before anyone is signed in (accepting an invitation): no token is sent.</summary>
    public Task<T> PostAnonymousAsync<T>(string path, object? body, CancellationToken ct = default) =>
        SendAsync<T>(HttpMethod.Post, path, body, false, ct);

    public Task<T> PutAsync<T>(string path, object? body, CancellationToken ct = default) =>
        SendAsync<T>(HttpMethod.Put, path, body, true, ct);

    public Task PostAsync(string path, object? body, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, path, body, true, ct);

    public Task PutAsync(string path, object? body, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, path, body, true, ct);

    public Task DeleteAsync(string path, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, path, null, true, ct);

    /// <summary>Sends a file together with a few text fields (multipart/form-data), as the document endpoints expect.</summary>
    public async Task<T> UploadAsync<T>(string path, string fileName, string contentType, byte[] content,
        IReadOnlyDictionary<string, string> fields, CancellationToken ct = default)
    {
        // Built again for every attempt: a request (and its content) cannot be sent twice.
        HttpContent Form()
        {
            var form = new MultipartFormDataContent();
            foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            form.Add(file, "file", fileName);
            return form;
        }

        using var response = await SendRawAsync(HttpMethod.Post, path, null, true, ct, Form);
        return await ReadJsonAsync<T>(response, ct);
    }

    /// <summary>Fetches a file (a scan) with the token; the name comes from the server's Content-Disposition header.</summary>
    public async Task<DownloadedFile> DownloadAsync(string path, CancellationToken ct = default)
    {
        using var response = await SendRawAsync(HttpMethod.Get, path, null, true, ct);
        byte[] bytes;
        try
        {
            bytes = await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (HttpRequestException)
        {
            throw new ApiException(0, ErrorMessages.NotReachable);   // the connection dropped half way
        }
        var disposition = response.Content.Headers.ContentDisposition;
        var name = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"');
        return new DownloadedFile(string.IsNullOrWhiteSpace(name) ? "dokument" : name,
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream", bytes);
    }

    // ----- the work -------------------------------------------------------------------------

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, bool authorize, CancellationToken ct)
    {
        using var response = await SendRawAsync(method, path, body, authorize, ct);
        return await ReadJsonAsync<T>(response, ct);
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var value = await response.Content.ReadFromJsonAsync<T>(Json, ct);
            return value ?? throw new ApiException(response.StatusCode, "Poslužitelj je vratio prazan odgovor.");
        }
        catch (JsonException)
        {
            throw new ApiException(response.StatusCode, "Poslužitelj je vratio neočekivan odgovor.");
        }
    }

    private async Task SendAsync(HttpMethod method, string path, object? body, bool authorize, CancellationToken ct)
    {
        using var _ = await SendRawAsync(method, path, body, authorize, ct);
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string path, object? body, bool authorize, CancellationToken ct,
        Func<HttpContent>? content = null)
    {
        if (!authorize) return await SendOnceAsync(method, path, body, null, ct, content);

        var session = await tokens.LoadAsync();
        if (session is null || session.ExpiresAt <= _time.GetUtcNow())
            session = await RenewAsync(session, ct);   // no point asking with a token that is known to be useless

        try
        {
            return await SendOnceAsync(method, path, body, session.AccessToken, ct, content);
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // The server stopped this token early (for example the roles changed). One new token, one more try. A 401
            // means the server did nothing yet, so sending the same change again is safe.
            var next = await RenewAsync(session, ct);
            try
            {
                return await SendOnceAsync(method, path, body, next.AccessToken, ct, content);
            }
            catch (ApiException again) when (again.IsUnauthorized)
            {
                await ExpireAsync();
                throw new ApiException(HttpStatusCode.Unauthorized, ErrorMessages.SessionExpired);
            }
        }
    }

    private readonly SemaphoreSlim _renewing = new(1, 1);

    /// <summary>
    /// The next session after the given one. Screens load several things at once, so the first call that gets here
    /// renews and the others wait and use its result. Without a connection the session is kept for later.
    /// </summary>
    private async Task<Session> RenewAsync(Session? old, CancellationToken ct)
    {
        await _renewing.WaitAsync(ct);
        try
        {
            var current = await tokens.LoadAsync();
            if (current is not null && current.AccessToken != old?.AccessToken && current.ExpiresAt > _time.GetUtcNow())
                return current;   // someone else renewed it while we waited

            if (current?.RefreshToken is { Length: > 0 } refresh)
            {
                try
                {
                    using var response = await SendOnceAsync(HttpMethod.Post, "api/auth/refresh", new RefreshRequest(refresh), null, ct, null);
                    await KeepAsync(await ReadJsonAsync<LoginResponse>(response, ct));
                    return (await tokens.LoadAsync())!;
                }
                catch (ApiException ex) when (ex.IsUnauthorized) { }   // too old, or signed out elsewhere
            }

            await ExpireAsync();
            throw new ApiException(HttpStatusCode.Unauthorized, ErrorMessages.SessionExpired);
        }
        finally { _renewing.Release(); }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string path, object? body, string? accessToken,
        CancellationToken ct, Func<HttpContent>? content)
    {
        using var request = new HttpRequestMessage(method, path);
        if (content is not null) request.Content = content();
        else if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);

        if (accessToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException)
        {
            throw new ApiException(0, ErrorMessages.NotReachable);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            // The HttpClient gave up waiting: that is a timeout, not the person pressing cancel.
            throw new ApiException(0, ErrorMessages.NotReachable);
        }

        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            throw await ReadErrorAsync(response, ct);
        }
    }

    private async Task ExpireAsync()
    {
        await tokens.ClearAsync();
        SessionExpired?.Invoke();
    }

    /// <summary>Reads the server's problem details, or falls back to a text for the status.</summary>
    internal static async Task<ApiException> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        string? title = null;
        Dictionary<string, string[]>? errors = null;
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String)
                    title = t.GetString();
                if (doc.RootElement.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
                {
                    errors = new Dictionary<string, string[]>();
                    foreach (var field in e.EnumerateObject())
                        if (field.Value.ValueKind == JsonValueKind.Array)
                            errors[field.Name] = field.Value.EnumerateArray()
                                .Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray();
                }
            }
        }
        catch (JsonException)
        {
            // not JSON: the status text is used
        }

        // A message the server wrote on purpose (for example "Član je otišao iz kluba.") is shown as it is.
        // The generic titles of a framework (like "Bad Request") are not for people, so they are replaced.
        var message = errors?.Values.SelectMany(v => v).FirstOrDefault();
        if (message is null && title is not null && !LooksGeneric(title)) message = title;
        return new ApiException(response.StatusCode, message ?? ErrorMessages.ForStatus(response.StatusCode), errors);
    }

    private static readonly string[] GenericTitles =
    [
        "One or more validation errors occurred.", "Bad Request", "Not Found", "Unauthorized", "Forbidden",
        "Conflict", "Internal Server Error", "Service Unavailable", "Bad Gateway", "Too Many Requests", "An error occurred while processing your request."
    ];

    private static bool LooksGeneric(string title) => GenericTitles.Contains(title, StringComparer.OrdinalIgnoreCase);
}
