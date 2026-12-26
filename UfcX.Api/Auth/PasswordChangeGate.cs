namespace UfcX.Api.Auth;

/// <summary>
/// While a person still has a password that an admin made, the only thing their token opens is changing it. This is
/// enforced here, on the server, because a screen in the app can be skipped by calling the API directly.
/// </summary>
public static class PasswordChangeGate
{
    public const string Title = "Prvo promijeni privremenu lozinku.";

    public static void UsePasswordChangeGate(this WebApplication app) => app.Use(async (http, next) =>
    {
        var blocked = http.User.HasClaim(c => c.Type == AuthClaims.MustChangePassword) &&
                      http.GetEndpoint() is not null && !IsAllowed(http.Request.Path);
        if (!blocked)
        {
            await next(http);
            return;
        }
        await Results.Problem(title: Title, statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(http);
    });

    private static bool IsAllowed(PathString path) =>
        path.Equals("/api/me/password", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/health", StringComparison.OrdinalIgnoreCase);
}
