namespace Ultimate_Fight_Club_X.Services;

/// <summary>Who is signed in, as far as the screens need to know: which buttons to show. The server still decides what is allowed.</summary>
public class UserContext
{
    public IReadOnlyList<string> Roles { get; private set; } = [];

    public bool IsAdmin => Roles.Contains("admin", StringComparer.OrdinalIgnoreCase);

    public void Set(IEnumerable<string> roles) => Roles = roles.ToList();

    public void Clear() => Roles = [];
}
