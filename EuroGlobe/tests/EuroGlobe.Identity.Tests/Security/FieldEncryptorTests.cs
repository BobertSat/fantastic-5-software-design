using System.Security.Cryptography;
using EuroGlobe.Identity.Security;
using Microsoft.Extensions.Hosting;

namespace EuroGlobe.Identity.Tests.Security;

public sealed class FieldEncryptorTests
{
    private static readonly string KeyA = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    private static readonly string KeyB = Convert.ToBase64String(Enumerable.Range(101, 32).Select(i => (byte)i).ToArray());

    [Fact]
    public void Text_RoundTrips_AndIsPrefixedAndDifferentEveryTime()
    {
        var encryptor = TestSupport.Encryptor(KeyA);

        var first = encryptor.Encrypt("39405120001", EncryptionPurpose.PersonalCode);
        var second = encryptor.Encrypt("39405120001", EncryptionPurpose.PersonalCode);

        Assert.StartsWith(AesGcmFieldEncryptor.TextPrefix, first);
        Assert.DoesNotContain("39405120001", first);
        Assert.NotEqual(first, second); // random nonce
        Assert.Equal("39405120001", encryptor.Decrypt(first, EncryptionPurpose.PersonalCode));
        Assert.Equal("39405120001", encryptor.Decrypt(second, EncryptionPurpose.PersonalCode));
    }

    [Fact]
    public void Bytes_RoundTrip_WithAVersionByte()
    {
        var encryptor = TestSupport.Encryptor(KeyA);
        var file = "%PDF-1.7 test"u8.ToArray();

        var stored = encryptor.Encrypt(file, "doc");

        Assert.Equal(1, stored[0]);
        Assert.Equal(1 + 12 + file.Length + 16, stored.Length);
        Assert.Equal(file, encryptor.Decrypt(stored, "doc"));
    }

    [Fact]
    public void Decrypt_ForAnotherPurpose_Fails()
    {
        var encryptor = TestSupport.Encryptor(KeyA);
        var personalCode = encryptor.Encrypt("39405120001", EncryptionPurpose.PersonalCode);

        // Copying an encrypted personal code into the document number column doesn't give it back.
        Assert.ThrowsAny<CryptographicException>(() => encryptor.Decrypt(personalCode, EncryptionPurpose.DocumentNumber));
        Assert.ThrowsAny<CryptographicException>(() =>
            encryptor.Decrypt(encryptor.Encrypt([1, 2, 3], EncryptionPurpose.DocumentContent(Guid.NewGuid())), EncryptionPurpose.DocumentContent(Guid.NewGuid())));
    }

    [Fact]
    public void Decrypt_ChangedBytesOrAnotherKey_Fails()
    {
        var stored = TestSupport.Encryptor(KeyA).Encrypt([1, 2, 3, 4], "x");
        var tampered = stored.ToArray();
        tampered[^1] ^= 0x01;

        Assert.ThrowsAny<CryptographicException>(() => TestSupport.Encryptor(KeyA).Decrypt(tampered, "x"));
        Assert.ThrowsAny<CryptographicException>(() => TestSupport.Encryptor(KeyB).Decrypt(stored, "x"));
        Assert.ThrowsAny<CryptographicException>(() => TestSupport.Encryptor(KeyA).Decrypt([2, 0, 0], "x")); // unknown version
        Assert.ThrowsAny<CryptographicException>(() => TestSupport.Encryptor(KeyA).Decrypt(AesGcmFieldEncryptor.TextPrefix + "AAAA", "x")); // too short
    }

    [Fact]
    public void Decrypt_ValueWrittenBeforeEncryption_IsReturnedAsItIs()
    {
        Assert.Equal("39405120001", TestSupport.Encryptor(KeyA).Decrypt("39405120001", EncryptionPurpose.PersonalCode));
    }

    [Fact]
    public void Key_EmptyInDevelopment_IsTheFixedDevelopmentKey_SoDataSurvivesRestarts()
    {
        var stored = TestSupport.Encryptor().Encrypt("secret", "x");

        Assert.Equal("secret", TestSupport.Encryptor().Decrypt(stored, "x")); // a new instance = a restart
        Assert.Equal("secret", TestSupport.Encryptor(Convert.ToBase64String(AesGcmFieldEncryptor.DevelopmentKey)).Decrypt(stored, "x"));
    }

    [Fact]
    public void Key_EmptyOutsideDevelopment_FailsOnFirstUseWithAClearMessage()
    {
        var encryptor = TestSupport.Encryptor(environment: Environments.Production);

        var error = Assert.Throws<InvalidOperationException>(() => encryptor.Encrypt("secret", "x"));

        Assert.Equal(AesGcmFieldEncryptor.MissingKeyMessage, error.Message);
        Assert.Equal("legacy", encryptor.Decrypt("legacy", "x")); // plain values need no key
    }

    [Fact]
    public void Key_ConfiguredInProduction_IsUsed()
    {
        var stored = TestSupport.Encryptor(KeyA, Environments.Production).Encrypt("secret", "x");

        Assert.Equal("secret", TestSupport.Encryptor(KeyA).Decrypt(stored, "x"));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("not base64!", false)]
    [InlineData("AAAA", false)] // 3 bytes
    public void IsValidKey_NeedsExactly32Bytes(string key, bool expected)
    {
        Assert.Equal(expected, AesGcmFieldEncryptor.IsValidKey(key));
        Assert.True(AesGcmFieldEncryptor.IsValidKey(KeyA));
    }

    [Fact]
    public void OptionsValidator_RejectsAMalformedKey_ButAcceptsEmpty()
    {
        var validator = new IdentityModuleOptionsValidator();

        Assert.True(validator.Validate(null, new IdentityModuleOptions()).Succeeded);
        Assert.True(validator.Validate(null, new IdentityModuleOptions { Encryption = new EncryptionSettings { Key = KeyA } }).Succeeded);
        Assert.False(validator.Validate(null, new IdentityModuleOptions { Encryption = new EncryptionSettings { Key = "short" } }).Succeeded);
    }
}
