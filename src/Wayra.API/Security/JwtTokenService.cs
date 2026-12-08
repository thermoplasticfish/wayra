using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Wayra.API.Repositories;
using Wayra.Domain.Contracts;

namespace Wayra.API.Security;

public sealed class JwtTokenService
{
    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _accessTokenMinutes;
    private readonly int _refreshTokenDays;
    private readonly SymmetricSecurityKey _signingKey;
    private readonly SigningCredentials _credentials;

    public JwtTokenService(IConfiguration configuration, IHostEnvironment environment)
    {
        _issuer = configuration["Jwt:Issuer"] ?? "Wayra.API";
        _audience = configuration["Jwt:Audience"] ?? "Wayra.Mobile";
        _accessTokenMinutes = configuration.GetValue("Jwt:AccessTokenMinutes", 30);
        _refreshTokenDays = configuration.GetValue("Jwt:RefreshTokenDays", 7);

        var configuredKey = configuration["Jwt:SigningKey"];
        byte[] keyBytes;
        if (!string.IsNullOrWhiteSpace(configuredKey))
        {
            keyBytes = Encoding.UTF8.GetBytes(configuredKey);
            if (keyBytes.Length < 32)
            {
                throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");
            }
        }
        else if (environment.IsDevelopment())
        {
            keyBytes = LoadOrCreateDevelopmentKey(WayraStorageOptions.ResolveDataDirectory(configuration, environment));
        }
        else
        {
            throw new InvalidOperationException("Jwt:SigningKey must be configured outside Development.");
        }

        _signingKey = new SymmetricSecurityKey(keyBytes);
        _credentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256);
    }

    public TokenValidationParameters CreateValidationParameters() => new()
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = _signingKey,
        ValidateIssuer = true,
        ValidIssuer = _issuer,
        ValidateAudience = true,
        ValidAudience = _audience,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(10)
    };

    public (AuthSessionResponse Response, RefreshSessionRecord RefreshRecord) IssueSession(UserRecord user)
    {
        var now = DateTimeOffset.UtcNow;
        var accessExpires = now.AddMinutes(_accessTokenMinutes);
        var refreshExpires = now.AddDays(_refreshTokenDays);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };

        var jwt = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: accessExpires.UtcDateTime,
            signingCredentials: _credentials);

        var accessToken = new JwtSecurityTokenHandler().WriteToken(jwt);
        var rawRefreshToken = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var refreshHash = HashRefreshToken(rawRefreshToken);

        var response = new AuthSessionResponse(
            accessToken,
            rawRefreshToken,
            accessExpires,
            new UserProfileDto(user.Id, user.Email));

        var refreshRecord = new RefreshSessionRecord(refreshHash, user.Id, refreshExpires);
        return (response, refreshRecord);
    }

    public static string HashRefreshToken(string rawRefreshToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawRefreshToken));
        return Convert.ToHexString(bytes);
    }

    private static byte[] LoadOrCreateDevelopmentKey(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        var keyFilePath = Path.Combine(dataDirectory, "dev-jwt.key");
        if (File.Exists(keyFilePath))
        {
            try
            {
                var existing = Convert.FromBase64String(File.ReadAllText(keyFilePath).Trim());
                if (existing.Length >= 32)
                {
                    return existing;
                }
            }
            catch (FormatException)
            {
                // Regenerate invalid local dev key file below.
            }
        }

        var generated = RandomNumberGenerator.GetBytes(32);
        File.WriteAllText(keyFilePath, Convert.ToBase64String(generated));
        return generated;
    }
}
