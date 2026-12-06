using System.Net;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using EuroGlobe.Investments.RoundUps;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EuroGlobe.Investments.Tests;

public sealed class ModuleTests
{
    private const string UnusedDatabase = "Host=localhost;Database=unused;Username=u;Password=p";

    private sealed class Api : WebApplicationFactory<Program>
    {
        public IServiceCollection? Registrations { get; private set; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", "");
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.ConfigureServices(services => Registrations = services);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void DbContext_WithoutConnectionString_FailsOnlyWhenUsed(string? connectionString)
    {
        using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        using var scope = provider.CreateScope();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<InvestmentsDbContext>());

        Assert.Equal(InvestmentsModule.MissingConnectionStringMessage, ex.Message);
    }

    [Fact]
    public void DbContext_WithConnectionString_UsesInvestmentsSchema()
    {
        using var provider = TestSupport.BuildModule(UnusedDatabase);
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<InvestmentsDbContext>();

        Assert.Equal(InvestmentsDbContext.Schema, db.Model.GetDefaultSchema());
    }

    [Fact]
    public void PriceStore_WithoutDatabase_IsOneSharedInMemoryStore()
    {
        using var provider = TestSupport.BuildModule();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var store = first.ServiceProvider.GetRequiredService<IPriceQuoteStore>();

        Assert.IsType<InMemoryPriceQuoteStore>(store);
        Assert.Same(store, second.ServiceProvider.GetRequiredService<IPriceQuoteStore>());
    }

    [Fact]
    public void PriceStore_WithDatabase_IsTheDatabaseStore()
    {
        using var provider = TestSupport.BuildModule(UnusedDatabase);
        using var scope = provider.CreateScope();

        Assert.IsType<EfPriceQuoteStore>(scope.ServiceProvider.GetRequiredService<IPriceQuoteStore>());
    }

    [Fact]
    public void MarketPriceService_AndCatalog_AreRegistered()
    {
        using var provider = TestSupport.BuildModule();
        using var scope = provider.CreateScope();

        Assert.IsType<MarketPriceService>(scope.ServiceProvider.GetRequiredService<IMarketPriceService>());
        Assert.Equal(["BTC", "SPY"], scope.ServiceProvider.GetRequiredService<IAssetCatalog>().GetAll().Select(a => a.Symbol));
    }

    [Fact]
    public void AddInvestmentsModule_CalledTwice_RegistersServicesOnce()
    {
        var services = new ServiceCollection();
        var configuration = TestSupport.Configuration();

        services.AddInvestmentsModule(configuration);
        services.AddInvestmentsModule(configuration);

        Assert.Single(services, s => s.ServiceType == typeof(IMarketPriceService));
        Assert.Single(services, s => s.ServiceType == typeof(IPriceQuoteStore));
    }

    [Fact]
    public void RoundUpSubscriber_OnlyWithDatabase()
    {
        static int Subscribers(params (string, string?)[] settings)
        {
            var services = new ServiceCollection();
            services.AddInvestmentsModule(TestSupport.Configuration(settings));
            return services.Count(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(RoundUpSubscriber));
        }

        Assert.Equal(0, Subscribers());
        Assert.Equal(1, Subscribers(("ConnectionStrings:EuroGlobe", UnusedDatabase)));
    }

    [Fact]
    public void SnapshotJob_OnlyWithDatabase_RegisteredOnce()
    {
        static int Jobs(int times, params (string, string?)[] settings)
        {
            var services = new ServiceCollection();
            for (var i = 0; i < times; i++)
            {
                services.AddInvestmentsModule(TestSupport.Configuration(settings));
            }

            // JobRegistration is internal to the Jobs module; one per AddRecurringJob call.
            return services.Count(s => s.ServiceType == typeof(EuroGlobe.Investments.Analytics.PortfolioSnapshotJob))
                + services.Count(s => s.ServiceType.Name == "JobRegistration");
        }

        Assert.Equal(0, Jobs(1));
        Assert.Equal(2, Jobs(1, ("ConnectionStrings:EuroGlobe", UnusedDatabase)));
        Assert.Equal(2, Jobs(2, ("ConnectionStrings:EuroGlobe", UnusedDatabase)));
    }

    [Fact]
    public async Task Api_WithInvestmentsModule_StartsWithoutDatabase()
    {
        await using var api = new Api();

        var response = await api.CreateClient().GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = api.Services.CreateScope();
        Assert.IsType<MarketPriceService>(scope.ServiceProvider.GetRequiredService<IMarketPriceService>());
        Assert.Single(api.Registrations!, s => s.ServiceType == typeof(IMarketPriceService));
    }
}
