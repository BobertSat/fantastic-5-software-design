using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EuroGlobe.Investments;

public static class InvestmentsModule
{
    public const string ConnectionStringName = "EuroGlobe";

    internal const string MissingConnectionStringMessage =
        "The investments module needs ConnectionStrings:EuroGlobe (see ADR-J005 for the local Docker setup).";

    // Needs IClock (AddEuroGlobeJobs) and, from later steps, IAccountService and IEventBus.
    public static IServiceCollection AddInvestmentsModule(this IServiceCollection services, IConfiguration configuration)
    {
        // The app must still start without a database (teammates without Docker); only using it fails.
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<InvestmentsDbContext>(db =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(MissingConnectionStringMessage);
            }

            db.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", InvestmentsDbContext.Schema))
                .UseSnakeCaseNamingConvention();
        });

        services.TryAddSingleton<IAssetCatalog, InMemoryAssetCatalog>();

        // Prices still work without a database; the last known price is then kept only until the app stops.
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            services.TryAddSingleton<IPriceQuoteStore, InMemoryPriceQuoteStore>();
        }
        else
        {
            services.TryAddScoped<IPriceQuoteStore, EfPriceQuoteStore>();
        }

        services.TryAddScoped<IMarketPriceService, MarketPriceService>();

        return services;
    }
}
