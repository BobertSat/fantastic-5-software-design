using System.Net;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Tests.TestDoubles;

namespace EuroGlobe.Investments.Tests.MarketData;

public class YahooFinancePriceSourceTests
{
    private const string BaseUrl = "https://yahoo.test/";

    private static readonly Asset Spy = new("SPY", "S&P 500 ETF", AssetType.Etf, "USD", "SPY");

    private readonly FakeFxRateSource _fx = new(0.92584m);

    private YahooFinancePriceSource Source(HttpStatusCode status, string body, out StubHttpHandler handler) =>
        new(StubHttpHandler.Client(BaseUrl, status, body, out handler), _fx);

    private static string Chart(string meta) => """{"chart":{"result":[{"meta":""" + meta + """}],"error":null}}""";

    [Fact]
    public async Task GetPrice_ConvertsTheUsdPriceToEuro()
    {
        var source = Source(HttpStatusCode.OK, Chart("""{"currency":"USD","symbol":"SPY","regularMarketPrice":728.08}"""), out var handler);

        var price = await source.GetPriceEurAsync(Spy, CancellationToken.None);

        Assert.Equal(674.0855872m, price); // 728.08 × 0.92584
        Assert.Equal(new Uri("https://yahoo.test/v8/finance/chart/SPY?range=1d&interval=1d"), Assert.Single(handler.Requests));
        Assert.Equal(("USD", "EUR"), Assert.Single(_fx.Calls));
    }

    [Fact]
    public async Task GetPrice_RoundsToEightDecimals()
    {
        var source = Source(HttpStatusCode.OK, Chart("""{"currency":"USD","regularMarketPrice":728.0800170898438}"""), out _);

        var price = await source.GetPriceEurAsync(Spy, CancellationToken.None);

        Assert.Equal(674.08560302m, price); // 674.0856030224…
    }

    [Fact]
    public async Task GetPrice_QuotedInEuro_IsNotConverted()
    {
        var source = Source(HttpStatusCode.OK, Chart("""{"currency":"EUR","regularMarketPrice":512.5}"""), out _);

        var price = await source.GetPriceEurAsync(Spy, CancellationToken.None);

        Assert.Equal(512.5m, price);
        Assert.Equal(("EUR", "EUR"), Assert.Single(_fx.Calls));
    }

    [Theory]
    [InlineData("""{"regularMarketPrice":728.08}""")]
    [InlineData("""{"currency":null,"regularMarketPrice":728.08}""")]
    [InlineData("""{"currency":"","regularMarketPrice":728.08}""")]
    public async Task GetPrice_WithoutCurrency_UsesTheCatalogCurrency(string meta)
    {
        var source = Source(HttpStatusCode.OK, Chart(meta), out _);

        await source.GetPriceEurAsync(Spy, CancellationToken.None);

        Assert.Equal(("USD", "EUR"), Assert.Single(_fx.Calls));
    }

    [Theory]
    [InlineData("""{"chart":{"result":null,"error":{"code":"Not Found"}}}""")]
    [InlineData("""{"chart":{"result":[],"error":null}}""")]
    [InlineData("""{"chart":{"result":[{}],"error":null}}""")]
    [InlineData("""{"chart":{"result":["SPY"],"error":null}}""")]
    [InlineData("""{"chart":"none"}""")]
    [InlineData("""{"finance":{}}""")]
    [InlineData("[]")]
    public async Task GetPrice_AnswerWithoutChartMeta_Throws(string body)
    {
        var source = Source(HttpStatusCode.OK, body, out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetPriceEurAsync(Spy, CancellationToken.None));

        Assert.Equal("Yahoo Finance answer has no 'chart.result[0].meta'.", ex.Message);
        Assert.Empty(_fx.Calls);
    }

    [Theory]
    [InlineData("""{"currency":"USD"}""")]
    [InlineData("""{"currency":"USD","regularMarketPrice":0}""")]
    public async Task GetPrice_MetaWithoutPrice_Throws(string meta)
    {
        var source = Source(HttpStatusCode.OK, Chart(meta), out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetPriceEurAsync(Spy, CancellationToken.None));

        Assert.Contains("regularMarketPrice", ex.Message);
    }

    [Fact]
    public async Task GetPrice_TooManyRequests_Throws()
    {
        var source = Source(HttpStatusCode.TooManyRequests, "Edge: Too Many Requests", out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetPriceEurAsync(Spy, CancellationToken.None));

        Assert.Contains("Yahoo Finance answered 429", ex.Message);
    }

    [Fact]
    public void Source_HandlesOnlyEtfs()
    {
        var source = Source(HttpStatusCode.OK, "{}", out _);

        Assert.Equal("Yahoo Finance", source.Name);
        Assert.True(source.CanHandle(Spy));
        Assert.False(source.CanHandle(new Asset("BTC", "Bitcoin", AssetType.Crypto, "EUR", "bitcoin")));
    }

    [Fact]
    public async Task GetPrice_NullAsset_Throws()
    {
        var source = Source(HttpStatusCode.OK, "{}", out _);

        await Assert.ThrowsAsync<ArgumentNullException>(() => source.GetPriceEurAsync(null!, CancellationToken.None));
    }
}
