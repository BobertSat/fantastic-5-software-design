using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Jobs;
using EuroGlobe.Leasing.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace EuroGlobe.Leasing;

public static class LeasingModule
{
    public const string ConnectionStringName = "EuroGlobe";

    internal const string MissingConnectionStringMessage =
        "The leasing module needs ConnectionStrings:EuroGlobe (see ADR-J005 for the local Docker setup).";

    public static IServiceCollection AddLeasingModule(this IServiceCollection services, IConfiguration configuration)
    {
        var options = LeasingOptionsLoader.Load(configuration);
        services.AddSingleton(options);
        services.AddSingleton<PaymentCalculator>();
        services.AddScoped<IInsuranceService, MockInsuranceService>();
        services.AddScoped<IDealerService, MockDealerService>();
        services.AddScoped<LeasingFacade>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HeaderCurrentUser>();
        services.AddSingleton<IKycStatus, ConfiguredKycStatus>();
        services.AddScoped<ILeasingService, LeasingService>();

        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            // Shared with the jobs module when both are registered: one database, one connection pool.
            services.TryAddSingleton(_ => NpgsqlDataSource.Create(connectionString));

            // Only with a database: the job registry builds every job at first use, and a job whose DbContext
            // can't be created would break the job list for all modules (ADR-L005).
            services.AddRecurringJob<LeasingBillingJob>();
        }

        // Registered even without a database so the API still starts for teammates without Docker;
        // only resolving the context fails, with a message that says what is missing.
        services.AddDbContext<LeasingDbContext>((sp, db) =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(MissingConnectionStringMessage);
            }

            db.UseNpgsql(
                    sp.GetRequiredService<NpgsqlDataSource>(),
                    npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", LeasingDbContext.Schema))
                .UseSnakeCaseNamingConvention();
        });

        return services;
    }
}
