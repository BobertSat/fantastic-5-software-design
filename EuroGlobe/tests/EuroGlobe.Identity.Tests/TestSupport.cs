using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Security;
using EuroGlobe.Identity.Tests.Fakes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace EuroGlobe.Identity.Tests;

internal static class TestSupport
{
    /// <summary>A valid personal code (the spec's SCR-01A example 39405120000 fails its own checksum).</summary>
    public const string ValidPersonalCode = "39405120001";

    public const string ValidRepresentativeCode = "38801020007";

    public static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    public static IHostEnvironment Environment(string name) => new HostingEnvironment { EnvironmentName = name };

    /// <summary>The real encryptor with the given Base64 key (empty: the Development key).</summary>
    internal static AesGcmFieldEncryptor Encryptor(string key = "", string environment = "Development") =>
        new(Microsoft.Extensions.Options.Options.Create(new IdentityModuleOptions { Encryption = new EncryptionSettings { Key = key } }),
            Environment(environment));

    /// <summary>The production registration (<c>AddIdentityModule</c>) with fakes for teammates' services.</summary>
    public static ServiceProvider BuildModule(string environment, params (string Key, string? Value)[] settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Environment(environment));
        services.AddSingleton<IAuditLog, RecordingAuditLog>();
        services.AddSingleton<IEventBus, RecordingEventBus>();
        services.AddSingleton<IClock>(new FakeClock(DateTimeOffset.UtcNow));
        services.AddIdentityModule(Configuration(settings));
        return services.BuildServiceProvider(validateScopes: true);
    }

    public static ServiceProvider BuildModule(params (string Key, string? Value)[] settings) =>
        BuildModule(Environments.Development, settings);

    public static RegisterRequest Local(string email = "jonas@example.com", string personalCode = ValidPersonalCode) => new()
    {
        LegalType = LegalType.Local,
        FullName = "Jonas Kazlauskas",
        Email = email,
        Password = "secret123",
        Country = "LT",
        Phone = "+37060012345",
        Address = "Gedimino pr. 12-4, Vilnius",
        Kyc = new KycDocumentRequest { DocumentType = DocumentType.IdCard, DocumentNumber = "AB123456", Consent = true },
        Local = new LocalDetails { PersonalCode = personalCode },
    };

    public static RegisterRequest Foreign(string email = "carlos@example.com") => new()
    {
        LegalType = LegalType.Foreign,
        FullName = "Carlos Ruiz Garcia",
        Email = email,
        Password = "secret123",
        Country = "LT",
        Kyc = new KycDocumentRequest { DocumentType = DocumentType.Passport, DocumentNumber = "PA9823411", Consent = true },
        Foreign = new ForeignDetails
        {
            Nationality = "ES",
            Status = ResidentStatus.ErasmusStudent,
            University = "Vilnius University (MIF)",
            TaxCountry = "ES",
        },
    };

    public static RegisterRequest Business(string email = "viktoras@example.com") => new()
    {
        LegalType = LegalType.Business,
        FullName = "Viktoras Navickas",
        Email = email,
        Password = "secret123",
        Country = "LT",
        Kyc = new KycDocumentRequest { DocumentType = DocumentType.RegistryExtract, DocumentNumber = "RC-305891234", Consent = true },
        Business = new BusinessDetails
        {
            CompanyName = "Baltic FinTech Solutions UAB",
            RegistrationCode = "305891234",
            VatNumber = "LT100014234511",
            IndustryCode = "62.01",
            RepresentativePersonalCode = ValidRepresentativeCode,
        },
    };
}
