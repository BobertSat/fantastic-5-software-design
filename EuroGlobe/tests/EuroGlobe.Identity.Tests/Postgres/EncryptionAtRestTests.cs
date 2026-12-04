using System.Net.Http.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Postgres;

/// <summary>What actually lands in the database (spec §3.4 "AES-256 encryption at rest"; ADR-S007).</summary>
[Collection(PostgresCollection.Name)]
public sealed class EncryptionAtRestTests(PostgresFixture postgres)
{
    private static Task<string> RawAsync(IdentityDbApi api, string sql) =>
        api.WithDbAsync(db => db.Database.SqlQueryRaw<string>(sql).SingleAsync());

    [Fact]
    public async Task Registration_StoresPersonalCodeAndDocumentNumberEncrypted()
    {
        await using var api = new IdentityDbApi(await postgres.CreateDatabaseAsync());

        await api.RegisterAsync(TestSupport.Local());

        var personalCode = await RawAsync(api, "SELECT personal_code AS \"Value\" FROM identity.users");
        var documentNumber = await RawAsync(api, "SELECT document_number AS \"Value\" FROM identity.kyc_records");
        Assert.StartsWith(AesGcmFieldEncryptor.TextPrefix, personalCode);
        Assert.StartsWith(AesGcmFieldEncryptor.TextPrefix, documentNumber);
        Assert.DoesNotContain(TestSupport.ValidPersonalCode, personalCode);
        Assert.DoesNotContain("AB123456", documentNumber);

        var encryptor = TestSupport.Encryptor();
        Assert.Equal(TestSupport.ValidPersonalCode, encryptor.Decrypt(personalCode, EncryptionPurpose.PersonalCode));
        Assert.Equal("AB123456", encryptor.Decrypt(documentNumber, EncryptionPurpose.DocumentNumber));
    }

    [Fact]
    public async Task TwoFactorSetup_StoresTheSecretEncrypted_AndCodesStillWork()
    {
        await using var api = new IdentityDbApi(await postgres.CreateDatabaseAsync());

        var (_, userId, setupKey, usedStep) = await api.OnboardAsync(TestSupport.Local());

        var stored = await RawAsync(api, "SELECT two_factor_secret AS \"Value\" FROM identity.users");
        Assert.StartsWith(AesGcmFieldEncryptor.TextPrefix, stored);
        Assert.DoesNotContain(setupKey.Replace("-", ""), stored);
        await using var scope = api.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<IScaService>().VerifyTotpAsync(userId, IdentityDbApi.CodeAt(setupKey, usedStep + 1)));
    }

    [Fact]
    public async Task SecretStoredBeforeEncryptionExisted_StillWorks()
    {
        await using var api = new IdentityDbApi(await postgres.CreateDatabaseAsync());
        var request = TestSupport.Local();
        var (_, _, setupKey, usedStep) = await api.OnboardAsync(request);
        var plain = setupKey.Replace("-", "");

        // A local database from before this change holds the secret in plain text.
        await api.WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE identity.users SET two_factor_secret = {plain}"));

        var login = await api.LoginAsync(request.Email!, request.Password!, IdentityDbApi.CodeAt(setupKey, usedStep + 1));

        login.EnsureSuccessStatusCode();
        Assert.NotNull(await login.Content.ReadFromJsonAsync<LoginResult>(IdentityDbApi.Json));
    }
}
