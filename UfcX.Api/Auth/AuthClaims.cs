using System.Security.Claims;

namespace UfcX.Api.Auth;

public static class AuthClaims
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string ClubId = "club_id";
    public const string Role = "role";
    public const string TokenVersion = "ver";
    public const string MustChangePassword = "pwd_change";

    public static long GetUserId(this ClaimsPrincipal user) => long.Parse(user.FindFirstValue(UserId)!);
    public static long GetClubId(this ClaimsPrincipal user) => long.Parse(user.FindFirstValue(ClubId)!);
    public static IReadOnlyList<string> GetRoles(this ClaimsPrincipal user) =>
        user.FindAll(Role).Select(c => c.Value).ToList();
}
