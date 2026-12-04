using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EuroGlobe.Identity.Security;

/// <summary>
/// The key that signs and checks login tokens (ADR-S002). Created on first use, not at startup, so the API still
/// starts without a key (e.g. teammates' tests in Production); only issuing or checking a token then fails.
/// </summary>
internal sealed class JwtSigningKey
{
    internal const string MissingKeyMessage =
        "Identity:Jwt:SigningKey is not set. It is required outside Development (see ADR-S002).";

    private readonly Lazy<SymmetricSecurityKey> _key;

    public JwtSigningKey(IOptions<IdentityModuleOptions> options, IHostEnvironment environment, ILogger<JwtSigningKey> logger)
    {
        _key = new Lazy<SymmetricSecurityKey>(() => Create(options.Value.Jwt.SigningKey, environment, logger));
    }

    public SymmetricSecurityKey Key => _key.Value;

    private static SymmetricSecurityKey Create(string configuredKey, IHostEnvironment environment, ILogger logger)
    {
        if (configuredKey.Length > 0)
        {
            return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuredKey));
        }

        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException(MissingKeyMessage);
        }

        logger.LogWarning("Identity:Jwt:SigningKey is not set; using a random key. Login tokens stop working when the app restarts.");
        return new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(JwtSettings.MinSigningKeyLength));
    }
}

/// <summary>Issues the login token returned by <c>/api/auth/login</c> and describes how to check it (ADR-S002).</summary>
internal sealed class JwtTokenService(JwtSigningKey signingKey, IOptions<IdentityModuleOptions> options, TimeProvider time)
{
    public (string Token, DateTimeOffset ExpiresAt) Issue(Guid userId)
    {
        var jwt = options.Value.Jwt;
        var now = time.GetUtcNow();
        // JWT times have whole-second precision; return exactly what the token says.
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(now.AddMinutes(jwt.LifetimeMinutes).ToUnixTimeSeconds());

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            ]),
            SigningCredentials = new SigningCredentials(signingKey.Key, SecurityAlgorithms.HmacSha256),
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), expiresAt);
    }

    public static TokenValidationParameters ValidationParameters(JwtSettings jwt, JwtSigningKey signingKey) => new()
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        // Resolved per token, so a missing key only fails requests that actually send a token.
        IssuerSigningKeyResolver = (_, _, _, _) => [signingKey.Key],
        ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = JwtRegisteredClaimNames.Sub,
    };
}
