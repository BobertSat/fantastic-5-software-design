using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Identity.Security;

/// <summary>
/// What an encrypted value belongs to. It is bound to the ciphertext as associated data, so a value copied into
/// another column (or another user's document) fails to decrypt (ADR-S007).
/// </summary>
internal static class EncryptionPurpose
{
    public const string PersonalCode = "identity.users.personal_code";
    public const string TwoFactorSecret = "identity.users.two_factor_secret";
    public const string DocumentNumber = "identity.kyc_records.document_number";

    public static string DocumentContent(Guid documentId) => $"identity.kyc_documents.content:{documentId}";
}

/// <summary>Encryption at rest for sensitive fields and files (spec §3.4 "AES-256"; ADR-S007).</summary>
internal interface IFieldEncryptor
{
    string Encrypt(string plaintext, string purpose);

    /// <summary>Values written before encryption existed (no prefix) are returned as they are.</summary>
    string Decrypt(string stored, string purpose);

    byte[] Encrypt(byte[] plaintext, string purpose);

    byte[] Decrypt(byte[] stored, string purpose);
}

/// <summary>
/// AES-256-GCM: a random 96-bit nonce per value and a 128-bit tag, so any change to the stored bytes is detected.
/// Text is stored as <c>enc:v1:</c> + Base64(nonce | ciphertext | tag); bytes as 0x01 | nonce | ciphertext | tag.
/// </summary>
internal sealed class AesGcmFieldEncryptor : IFieldEncryptor
{
    public const string TextPrefix = "enc:v1:";
    private const byte BinaryVersion = 1;
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    internal const string MissingKeyMessage =
        "Identity:Encryption:Key is not set. It is required outside Development (see ADR-S007).";

    /// <summary>
    /// Development only, when no key is configured: a fixed, public key so local data stays readable across restarts.
    /// It protects nothing and must never be used for real data.
    /// </summary>
    internal static readonly byte[] DevelopmentKey = SHA256.HashData("EuroGlobe development encryption key - NOT SECRET"u8);

    private readonly Lazy<byte[]> _key;

    public AesGcmFieldEncryptor(IOptions<IdentityModuleOptions> options, IHostEnvironment environment)
    {
        _key = new Lazy<byte[]>(() => ResolveKey(options.Value.Encryption.Key, environment));
    }

    public string Encrypt(string plaintext, string purpose) =>
        TextPrefix + Convert.ToBase64String(Seal(Encoding.UTF8.GetBytes(plaintext), purpose));

    public string Decrypt(string stored, string purpose) =>
        stored.StartsWith(TextPrefix, StringComparison.Ordinal)
            ? Encoding.UTF8.GetString(Open(Convert.FromBase64String(stored[TextPrefix.Length..]), purpose))
            : stored;

    public byte[] Encrypt(byte[] plaintext, string purpose) => [BinaryVersion, .. Seal(plaintext, purpose)];

    public byte[] Decrypt(byte[] stored, string purpose) =>
        stored.Length > 0 && stored[0] == BinaryVersion
            ? Open(stored[1..], purpose)
            : throw new CryptographicException("Unknown encrypted data format.");

    internal static bool IsValidKey(string base64Key)
    {
        try
        {
            return Convert.FromBase64String(base64Key).Length == KeyBytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private byte[] Seal(byte[] plaintext, string purpose)
    {
        var sealedData = new byte[NonceBytes + plaintext.Length + TagBytes];
        var nonce = sealedData.AsSpan(0, NonceBytes);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key.Value, TagBytes);
        aes.Encrypt(nonce, plaintext, sealedData.AsSpan(NonceBytes, plaintext.Length), sealedData.AsSpan(NonceBytes + plaintext.Length), Encoding.UTF8.GetBytes(purpose));
        return sealedData;
    }

    private byte[] Open(byte[] sealedData, string purpose)
    {
        if (sealedData.Length < NonceBytes + TagBytes)
        {
            throw new CryptographicException("Encrypted value is too short.");
        }

        var plaintext = new byte[sealedData.Length - NonceBytes - TagBytes];
        using var aes = new AesGcm(_key.Value, TagBytes);
        aes.Decrypt(sealedData.AsSpan(0, NonceBytes), sealedData.AsSpan(NonceBytes, plaintext.Length), sealedData.AsSpan(NonceBytes + plaintext.Length), plaintext, Encoding.UTF8.GetBytes(purpose));
        return plaintext;
    }

    private static byte[] ResolveKey(string configuredKey, IHostEnvironment environment)
    {
        if (configuredKey.Length > 0)
        {
            return Convert.FromBase64String(configuredKey);
        }

        return environment.IsDevelopment() ? DevelopmentKey : throw new InvalidOperationException(MissingKeyMessage);
    }
}
