using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
namespace Pine.WebApi;

public sealed class TokenService(IConfiguration config)
{
    public static string Key(IConfiguration config)
    {
        var key = config["Jwt:Key"] ?? "";
        if (Encoding.UTF8.GetByteCount(key) < 32) throw new InvalidOperationException("Jwt__Key must contain at least 32 UTF-8 bytes");
        return key;
    }
    public object Issue(User user)
    {
        var expires = DateTime.UtcNow.AddMinutes(30);
        var token = new JwtSecurityToken(config["Jwt:Issuer"] ?? "pine", config["Jwt:Audience"] ?? "pine-api",
            [new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()), new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, user.Role)],
            expires: expires, signingCredentials: new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key(config))), SecurityAlgorithms.HmacSha256));
        return new { accessToken = new JwtSecurityTokenHandler().WriteToken(token), expiresAt = expires };
    }
}
