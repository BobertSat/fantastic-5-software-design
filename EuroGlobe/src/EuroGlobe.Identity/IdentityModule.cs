using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Audit;
using EuroGlobe.Identity.Cards;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Kyc;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Identity;

public static class IdentityModule
{
    public const string ConnectionStringName = "EuroGlobe";

    internal const string MissingConnectionStringMessage =
        "The identity module needs ConnectionStrings:EuroGlobe (see ADR-J005 for the local Docker setup).";

    /// <summary>
    /// Registers the identity module: options, the DbContext, registration, login and 2FA, the mocked KYC providers,
    /// JWT authentication, the audit log, cards and the shared <see cref="ICurrentUser"/>, <see cref="IKycStatusService"/>,
    /// <see cref="IUserDirectory"/>, <see cref="ICardService"/>, <see cref="IScaService"/> and (with a database)
    /// <see cref="IAuditLog"/>.
    /// The API must also call <c>app.UseAuthentication()</c>.
    /// </summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IdentityModuleOptions>()
            .Bind(configuration.GetSection(IdentityModuleOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<IdentityModuleOptions>, IdentityModuleOptionsValidator>());

        // The app must still start without a database (teammates without Docker); only using it fails.
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<IdentityDbContext>(db => UsePostgres(db, connectionString, IdentityDbContext.Schema));
        services.AddDbContext<AuditDbContext>(db => UsePostgres(db, connectionString, AuditDbContext.Schema));
        services.TryAddScoped<IAuditTrail, AuditTrail>();

        // The append-only audit log replaces the Accounts module's console log (ADR-S005). Without a database
        // (teammates' in-memory API tests) the console log stays, so those tests keep working.
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.RemoveAll<IAuditLog>();
            services.AddScoped<IAuditLog, PostgresAuditLog>();
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.TryAddSingleton<JwtSigningKey>();
        services.TryAddSingleton<JwtTokenService>();
        services.TryAddSingleton<IFieldEncryptor, AesGcmFieldEncryptor>();
        services.TryAddSingleton<TotpVerifier>();

        // Mocked external checks (ADR-S003); a real provider registered earlier wins.
        services.TryAddSingleton<IDocumentVerifier, MockDocumentVerifier>();
        services.TryAddSingleton<IAmlScreening, MockAmlScreening>();
        services.TryAddSingleton<IStateRegister, MockStateRegister>();
        services.TryAddScoped<KycFacade>();

        services.TryAddScoped<IRegistrationService, RegistrationService>();
        services.TryAddScoped<IAuthService, AuthService>();
        services.TryAddScoped<ITwoFactorService, TwoFactorService>();
        services.TryAddScoped<IKycDocumentService, KycDocumentService>();

        // Cards (ADR-S006): management for the API, and the shared ICardService the Payments module calls.
        services.TryAddSingleton<IPasswordHasher<Card>, PasswordHasher<Card>>();
        services.TryAddScoped<ICardManagementService, CardManagementService>();
        services.TryAddScoped<ICardService, CardPaymentAuthorizer>();

        // The real SCA check replaces the Accounts module's mock that accepted any 6 digits (ADR-S004). It needs the
        // database, so without one (teammates' in-memory API tests) the mock stays and those tests keep working.
        // Tests that need a fake still register their own in ConfigureTestServices, which runs after this.
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.RemoveAll<IScaService>();
            services.AddScoped<IScaService, TotpScaService>();
        }

        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentUser, HttpCurrentUser>();
        services.TryAddScoped<IKycStatusService, KycStatusService>();
        services.TryAddScoped<IUserDirectory, UserDirectory>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<JwtSigningKey, IOptions<IdentityModuleOptions>>((bearer, signingKey, options) =>
            {
                // Keep "sub" as "sub" instead of renaming it to the long XML name-identifier claim type.
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = JwtTokenService.ValidationParameters(options.Value.Jwt, signingKey);
            });

        return services;
    }

    private static void UsePostgres(DbContextOptionsBuilder db, string? connectionString, string schema)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(MissingConnectionStringMessage);
        }

        db.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", schema))
            .UseSnakeCaseNamingConvention();
    }
}
