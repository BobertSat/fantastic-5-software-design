using EuroGlobe.Mortgages.Application;
using EuroGlobe.Jobs;
using EuroGlobe.Mortgages.Euribor;
using EuroGlobe.Mortgages.Jobs;
using EuroGlobe.Mortgages.Persistence;
using EuroGlobe.Mortgages.Scoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages;

public static class MortgagesModule
{
    public const string ConnectionStringName = "EuroGlobe";

    internal const string MissingConnectionStringMessage =
        "The mortgages module needs ConnectionStrings:EuroGlobe (see ADR-J005 for the local Docker setup).";

    /// <summary>
    /// Registers the mortgage module: options (validated at startup), the DbContext and the placeholders for
    /// teammates' services that don't exist yet. Real implementations registered by other modules win.
    /// </summary>
    public static IServiceCollection AddMortgagesModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MortgageOptions>()
            .Bind(configuration.GetSection(MortgageOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MortgageOptions>, MortgageOptionsValidator>());

        // The app must still start without a database (teammates without Docker); only using it fails.
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<MortgagesDbContext>((sp, db) =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(MissingConnectionStringMessage);
            }

            db.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", MortgagesDbContext.Schema))
                .UseSnakeCaseNamingConvention()
                .AddInterceptors(sp.GetServices<IMortgagesDbInterceptor>());
        });

        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentUser, HttpCurrentUser>();
        services.TryAddSingleton<IMortgageKycGate, AlwaysVerifiedKycGate>();

        // Euribor comes from the database (set by the admin endpoint); without a database, from configuration.
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            services.TryAddScoped<ICentralBankAdapter, ConfiguredCentralBankAdapter>();
        }
        else
        {
            services.TryAddScoped<ICentralBankAdapter, CentralBankAdapter>();
        }

        services.TryAddScoped<IEuriborPublisher, EuriborPublisher>();
        services.TryAddScoped<IEuriborService, EuriborService>();
        services.TryAddScoped<InterestStrategyFactory>();
        services.TryAddScoped<IMortgageQuoteService, MortgageQuoteService>();

        // Scoring (SCR-07). The registration order is the order of the rows on SCR-07.
        services.TryAddSingleton<ICreditBureauService, MockCreditBureauService>();
        services.TryAddEnumerable(
        [
            ServiceDescriptor.Scoped<IScoringRule, CreditBureauRule>(),
            ServiceDescriptor.Scoped<IScoringRule, DtiRule>(),
            ServiceDescriptor.Scoped<IScoringRule, LtvRule>(),
            ServiceDescriptor.Scoped<IScoringRule, StressTestRule>(),
        ]);
        services.TryAddScoped<MortgageScorer>();

        // Needs IAccountService and IAuditLog (Accounts module) and IClock (AddEuroGlobeJobs).
        services.TryAddScoped<MortgageAccess>();
        services.TryAddScoped<MortgageAudit>();
        services.TryAddScoped<IMortgageService, MortgageService>();
        // Also needs IScaService (Identity module).
        services.TryAddScoped<MortgageMoneyMovement>();
        services.TryAddScoped<IMortgageContractService, MortgageContractService>();
        services.TryAddScoped<MortgageRepaymentProcessor>();
        services.TryAddScoped<IMortgageRepaymentService, MortgageRepaymentService>();
        services.TryAddScoped<IMortgageEarlyRepaymentService, MortgageEarlyRepaymentService>();

        // For member 5's dashboard (SCR-05; ADR-M022).
        services.TryAddScoped<Contracts.Interfaces.IMortgageSummaryService, MortgageSummaryService>();

        // The daily repayment run needs the database, so it exists only when one is configured (ADR-M009).
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddRecurringJob<MortgageRepaymentJob>();
        }

        return services;
    }
}
