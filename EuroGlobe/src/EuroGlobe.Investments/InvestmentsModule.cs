using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Analytics;
using EuroGlobe.Investments.Application;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using EuroGlobe.Investments.RoundUps;
using EuroGlobe.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Investments;

public static class InvestmentsModule
{
    public const string ConnectionStringName = "EuroGlobe";

    internal const string MissingConnectionStringMessage =
        "The investments module needs ConnectionStrings:EuroGlobe (see ADR-J005 for the local Docker setup).";

    // Needs IClock (AddEuroGlobeJobs), IEventBus, IAccountService and IAuditLog (Accounts), IKycStatusService and IScaService (Identity).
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
        AddPriceSources(services, configuration);

        // Display exchange rates, e.g. EUR/USD on the dashboard (ADR-I012); no database needed.
        services.TryAddSingleton<ExchangeRateCache>();
        services.TryAddScoped<IExchangeRateService, ExchangeRateService>();

        // Round-ups need the receipts table, so without a database payments simply aren't rounded up (ADR-I006).
        services.TryAddScoped<RoundUpInvestor>();
        services.TryAddScoped<IInvestmentService, InvestmentService>();
        services.TryAddScoped<TradeSupport>();
        services.TryAddScoped<IManualBuyService, ManualBuyService>();
        services.TryAddScoped<IManualSellService, ManualSellService>();
        services.TryAddScoped<IInvestmentSummaryService, InvestmentSummaryService>();
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddHostedService<RoundUpSubscriber>();

            // The daily history for the performance chart (ADR-I009). Guarded: AddRecurringJob would register it twice.
            if (services.All(d => d.ServiceType != typeof(PortfolioSnapshotJob)))
            {
                services.AddRecurringJob<PortfolioSnapshotJob>();
            }
        }

        return services;
    }

    // Real market data APIs behind IPriceSource / IFxRateSource (ADR-I002, ADR-I005).
    private static void AddPriceSources(IServiceCollection services, IConfiguration configuration)
    {
        // AddHttpClient would add the headers a second time if the module were registered twice.
        if (services.Any(s => s.ServiceType == typeof(IValidateOptions<MarketDataOptions>)))
        {
            return;
        }

        services.AddOptions<MarketDataOptions>()
            .Bind(configuration.GetSection(MarketDataOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MarketDataOptions>, MarketDataOptionsValidator>();

        services.AddHttpClient<CoinGeckoPriceSource>((sp, http) =>
            {
                var options = Configure(sp, http, o => o.CoinGeckoBaseUrl);
                if (!string.IsNullOrWhiteSpace(options.CoinGeckoApiKey))
                {
                    // A header, not a query parameter, so the key never appears in a URL or an error message.
                    http.DefaultRequestHeaders.Add(CoinGeckoPriceSource.ApiKeyHeader, options.CoinGeckoApiKey);
                }
            })
            // Request logging shows "*" instead of any header value, so the key never reaches the logs.
            .RedactLoggedHeaders(_ => true);
        services.AddHttpClient<YahooFinancePriceSource>((sp, http) => Configure(sp, http, o => o.YahooFinanceBaseUrl));
        services.AddHttpClient<IFxRateSource, FrankfurterFxRateSource>((sp, http) => Configure(sp, http, o => o.FrankfurterBaseUrl));

        // MarketPriceService uses the first source that can handle the asset.
        services.TryAddEnumerable(ServiceDescriptor.Transient<IPriceSource, CoinGeckoPriceSource>(sp => sp.GetRequiredService<CoinGeckoPriceSource>()));
        services.TryAddEnumerable(ServiceDescriptor.Transient<IPriceSource, YahooFinancePriceSource>(sp => sp.GetRequiredService<YahooFinancePriceSource>()));
    }

    private static MarketDataOptions Configure(IServiceProvider services, HttpClient http, Func<MarketDataOptions, string> baseUrl)
    {
        var options = services.GetRequiredService<IOptions<MarketDataOptions>>().Value;

        http.BaseAddress = new Uri(baseUrl(options));
        http.DefaultRequestHeaders.UserAgent.ParseAdd(MarketDataOptions.UserAgent);
        // MarketPriceService gives up after 3 s anyway; this only stops a forgotten request from hanging.
        http.Timeout = TimeSpan.FromSeconds(10);

        return options;
    }
}
