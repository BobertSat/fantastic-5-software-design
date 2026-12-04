using Microsoft.Extensions.Options;

namespace EuroGlobe.Identity;

/// <summary>Settings under <c>Identity</c> in appsettings.</summary>
public sealed class IdentityModuleOptions
{
    public const string SectionName = "Identity";

    public JwtSettings Jwt { get; set; } = new();

    public KycMockSettings Kyc { get; set; } = new();

    public EncryptionSettings Encryption { get; set; } = new();
}

/// <summary>Encryption at rest (ADR-S007).</summary>
public sealed class EncryptionSettings
{
    /// <summary>
    /// Base64 of 32 random bytes (AES-256). Never commit a real one. If empty, Development uses a fixed, public
    /// development key; other environments can't read or write encrypted data until it is set.
    /// </summary>
    public string Key { get; set; } = "";
}

/// <summary>Login token settings (ADR-S002).</summary>
public sealed class JwtSettings
{
    internal const int MinSigningKeyLength = 32;

    public string Issuer { get; set; } = "EuroGlobe";

    public string Audience { get; set; } = "EuroGlobe";

    /// <summary>
    /// HMAC-SHA256 key, at least 32 characters. Never commit a real one. If empty, Development uses a random key
    /// per app start; other environments can't issue or accept tokens until it is set.
    /// </summary>
    public string SigningKey { get; set; } = "";

    public int LifetimeMinutes { get; set; } = 60;
}

/// <summary>The configurable reject rules of the mocked KYC/AML and State Registers checks (ADR-S003).</summary>
public sealed class KycMockSettings
{
    public List<string> RejectedDocumentNumbers { get; set; } = [];

    public List<string> SanctionedNames { get; set; } = [];

    /// <summary>ISO 3166-1 alpha-2 codes.</summary>
    public List<string> HighRiskCountries { get; set; } = [];

    public List<string> UnknownCompanyCodes { get; set; } = [];
}

internal sealed class IdentityModuleOptionsValidator : IValidateOptions<IdentityModuleOptions>
{
    public ValidateOptionsResult Validate(string? name, IdentityModuleOptions options)
    {
        var errors = new List<string>();
        var jwt = options.Jwt;

        if (string.IsNullOrWhiteSpace(jwt.Issuer) || string.IsNullOrWhiteSpace(jwt.Audience))
        {
            errors.Add("Identity:Jwt:Issuer and Identity:Jwt:Audience must not be empty.");
        }

        if (jwt.SigningKey.Length is > 0 and < JwtSettings.MinSigningKeyLength)
        {
            errors.Add($"Identity:Jwt:SigningKey must be at least {JwtSettings.MinSigningKeyLength} characters (or empty in Development).");
        }

        if (jwt.LifetimeMinutes is < 1 or > 1440)
        {
            errors.Add("Identity:Jwt:LifetimeMinutes must be between 1 and 1440.");
        }

        if (options.Encryption.Key.Length > 0 && !Security.AesGcmFieldEncryptor.IsValidKey(options.Encryption.Key))
        {
            errors.Add("Identity:Encryption:Key must be the Base64 of exactly 32 bytes (or empty in Development).");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
