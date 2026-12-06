using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace EuroGlobe.Investments.Tests.Postgres;

[Collection(PostgresCollection.Name)]
public sealed class EfPriceQuoteStoreTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = TestSupport.Now;

    private static async Task<T> WithStoreAsync<T>(string connectionString, Func<IPriceQuoteStore, Task<T>> action)
    {
        await using var provider = TestSupport.BuildModule(connectionString);
        await using var scope = provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IPriceQuoteStore>());
    }

    [Fact]
    public async Task Module_WithDatabase_UsesTheDatabaseStore()
    {
        var store = await WithStoreAsync(await postgres.CreateDatabaseAsync(), Task.FromResult);

        Assert.IsType<EfPriceQuoteStore>(store);
    }

    [Fact]
    public async Task GetLatest_ReturnsTheNewestQuoteOfThatAsset()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await WithStoreAsync(connectionString, async store =>
        {
            await store.SaveAsync(new PriceQuote("BTC", 80000m, Now.AddHours(-2), "CoinGecko"), CancellationToken.None);
            await store.SaveAsync(new PriceQuote("BTC", 81000.12345678m, Now.AddHours(-1), "CoinGecko"), CancellationToken.None);
            await store.SaveAsync(new PriceQuote("SPY", 500m, Now, "Yahoo Finance"), CancellationToken.None);
            return true;
        });

        var latest = await WithStoreAsync(connectionString, store => store.GetLatestAsync("btc", CancellationToken.None));

        Assert.NotNull(latest);
        Assert.Equal(("BTC", 81000.12345678m, Now.AddHours(-1), "CoinGecko"), (latest.AssetSymbol, latest.PriceEur, latest.FetchedAt, latest.Source));
    }

    [Fact]
    public async Task GetLatest_NoQuoteForAsset_ReturnsNull()
    {
        var latest = await WithStoreAsync(await postgres.CreateDatabaseAsync(), store => store.GetLatestAsync("BTC", CancellationToken.None));

        Assert.Null(latest);
    }

    [Fact]
    public async Task Save_Null_Throws()
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            WithStoreAsync<bool>(connectionString, async store =>
            {
                await store.SaveAsync(null!, CancellationToken.None);
                return true;
            }));
    }

    [Fact]
    public async Task MarketPrice_AfterRestartWithSourceDown_ReturnsTheStoredPriceAsStale()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var clock = new FakeClock(Now);
        var source = new FakePriceSource(AssetType.Crypto, 80000m);

        // Before the restart: the source works and the quote is stored.
        await WithStoreAsync(connectionString, store =>
            new MarketPriceService(new InMemoryAssetCatalog(), [source], store, clock, NullLogger<MarketPriceService>.Instance)
                .GetCurrentPriceAsync("BTC"));

        // After the restart (new provider and DbContext): the source is down.
        source.Fail = true;
        clock.UtcNow = Now.AddHours(1);
        var price = await WithStoreAsync(connectionString, store =>
            new MarketPriceService(new InMemoryAssetCatalog(), [source], store, clock, NullLogger<MarketPriceService>.Instance)
                .GetCurrentPriceAsync("BTC"));

        Assert.Equal((80000m, Now, true), (price.PriceEur, price.AsOf, price.IsStale));
    }
}
