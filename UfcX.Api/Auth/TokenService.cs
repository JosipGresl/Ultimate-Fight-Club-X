using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using UfcX.Api.Domain;

namespace UfcX.Api.Auth;

public class TokenService(IOptions<JwtOptions> options, TimeProvider time)
{
    private readonly JwtOptions _options = options.Value;

    /// <summary>A token is valid for exactly one club; its roles are the user's roles in that club.</summary>
    public (string Token, DateTimeOffset ExpiresAt) Create(AppUser user, long clubId, IEnumerable<string> roles)
    {
        var now = time.GetUtcNow();
        var expires = now.AddMinutes(_options.AccessTokenMinutes);

        var claims = new Dictionary<string, object>
        {
            [AuthClaims.UserId] = user.Id.ToString(),
            [AuthClaims.Email] = user.Email,
            [AuthClaims.Name] = user.DisplayName,
            [AuthClaims.ClubId] = clubId.ToString(),
            [AuthClaims.Role] = roles.ToArray(),
            [AuthClaims.TokenVersion] = user.TokenVersion.ToString()
        };

        if (user.MustChangePassword) claims[AuthClaims.MustChangePassword] = "true";

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey)),
                SecurityAlgorithms.HmacSha256)
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
