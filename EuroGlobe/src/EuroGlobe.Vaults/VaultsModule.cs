using EuroGlobe.Jobs;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Application.Withdrawals;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Vaults;

public static class VaultsModule
{
    public const string ConnectionStringName = "EuroGlobe";

    internal const string MissingConnectionStringMessage =
        "The vaults module needs ConnectionStrings:EuroGlobe (see ADR-J005 for the local Docker setup).";

    public static IServiceCollection AddVaultsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<VaultsOptions>()
            .Bind(configuration.GetSection(VaultsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<VaultsOptions>, VaultsOptionsValidator>());

        // The app must still start without a database (teammates without Docker); only using it fails.
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<VaultsDbContext>(db =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(MissingConnectionStringMessage);
            }

            db.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", VaultsDbContext.Schema))
                .UseSnakeCaseNamingConvention();
        });

        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentUser, HttpCurrentUser>();

        // Temporary until Contracts can open group accounts (ADR-V002); a real gateway registered earlier wins.
        services.TryAddSingleton<IVaultAccountGateway, InMemoryVaultAccountGateway>();

        services.TryAddScoped<IVaultService, VaultService>();
        services.TryAddScoped<IVaultDemoService, VaultDemoService>();
        services.TryAddSingleton<IVaultNotifier, LoggingVaultNotifier>();
        services.TryAddScoped<WithdrawalChain>();
        services.TryAddScoped<WithdrawalOutcomes>();
        services.TryAddScoped<IWithdrawalService, WithdrawalService>();

        // Only with a database: the job registry builds every job at first use, and a job whose DbContext
        // can't be created would break the job list for all modules (ADR-V006).
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddRecurringJob<WithdrawalExpiryJob>();
        }
        return services;
    }
}
