namespace UfcX.Api.Auth;

public class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "ufcx-api";
    public string Audience { get; set; } = "ufcx-app";

    /// <summary>At least 32 bytes. Comes from user-secrets / an environment variable, never from the repo.</summary>
    public string SigningKey { get; set; } = "";

    public int AccessTokenMinutes { get; set; } = 30;
}
