using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Pine.Shared;

public static class PineJwt
{
    public static SymmetricSecurityKey SigningKey(IConfiguration config)
    {
        var key = Encoding.UTF8.GetBytes(config["Jwt:Key"] ?? "");
        if (key.Length < 32) throw new InvalidOperationException("Jwt__Key must contain at least 32 UTF-8 bytes");
        return new SymmetricSecurityKey(key);
    }

    public static TokenValidationParameters Validation(IConfiguration config) => new()
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = SigningKey(config),
        ValidateIssuer = true,
        ValidIssuer = config["Jwt:Issuer"] ?? "pine",
        ValidateAudience = true,
        ValidAudience = config["Jwt:Audience"] ?? "pine-api",
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(10)
    };
}
