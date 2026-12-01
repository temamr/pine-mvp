using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Pine.Shared;
namespace Pine.WebApi;

public sealed class TokenService(IConfiguration config)
{
    public object Issue(User user)
    {
        var expires = DateTime.UtcNow.AddMinutes(30);
        var token = new JwtSecurityToken(config["Jwt:Issuer"] ?? "pine", config["Jwt:Audience"] ?? "pine-api",
            [new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()), new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, user.Role)],
            expires: expires, signingCredentials: new(PineJwt.SigningKey(config), SecurityAlgorithms.HmacSha256));
        return new { accessToken = new JwtSecurityTokenHandler().WriteToken(token), expiresAt = expires };
    }
}
