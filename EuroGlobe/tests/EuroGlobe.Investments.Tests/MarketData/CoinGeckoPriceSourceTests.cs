using System.Net;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Tests.TestDoubles;

namespace EuroGlobe.Investments.Tests.MarketData;

public class CoinGeckoPriceSourceTests
{
    private const string BaseUrl = "https://coingecko.test/api/v3/";

    private static readonly Asset Bitcoin = new("BTC", "Bitcoin", AssetType.Crypto, "EUR", "bitcoin");

    private static CoinGeckoPriceSource Source(HttpStatusCode status, string body, out StubHttpHandler handler, string mediaType = "application/json") =>
        new(StubHttpHandler.Client(BaseUrl, status, body, out handler, mediaType));

    [Fact]
    public async Task GetPrice_ReadsTheEuroPriceOfTheCoin()
    {
        var source = Source(HttpStatusCode.OK, """{"bitcoin":{"eur":38909.12}}""", out var handler);

        var price = await source.GetPriceEurAsync(Bitcoin, CancellationToken.None);

        Assert.Equal(38909.12m, price);
        Assert.Equal(new Uri("https://coingecko.test/api/v3/simple/price?ids=bitcoin&vs_currencies=eur"), Assert.Single(handler.Requests));
    }

    [Fact]
    public void Source_HandlesOnlyCrypto()
    {
        var source = Source(HttpStatusCode.OK, "{}", out _);

        Assert.Equal("CoinGecko", source.Name);
        Assert.True(source.CanHandle(Bitcoin));
        Assert.False(source.CanHandle(new Asset("SPY", "S&P 500 ETF", AssetType.Etf, "USD", "SPY")));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"bitcoin":{}}""")]
    [InlineData("""{"bitcoin":{"usd":41000}}""")]
    [InlineData("""{"bitcoin":{"eur":0}}""")]
    [InlineData("""{"bitcoin":{"eur":-5}}""")]
    [InlineData("""{"bitcoin":{"eur":"38909"}}""")]
    [InlineData("""{"bitcoin":["eur"]}""")]
    [InlineData("[]")]
    public async Task GetPrice_AnswerWithoutAPositiveEuroPrice_Throws(string body)
    {
        var source = Source(HttpStatusCode.OK, body, out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetPriceEurAsync(Bitcoin, CancellationToken.None));

        Assert.Contains("bitcoin.eur", ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetPrice_ErrorStatus_Throws(HttpStatusCode status)
    {
        var source = Source(status, "{}", out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetPriceEurAsync(Bitcoin, CancellationToken.None));

        Assert.Contains($"CoinGecko answered {(int)status}", ex.Message);
    }

    [Fact]
    public async Task GetPrice_NotJson_Throws()
    {
        var source = Source(HttpStatusCode.OK, "<html>maintenance</html>", out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetPriceEurAsync(Bitcoin, CancellationToken.None));

        Assert.Equal("CoinGecko did not answer with JSON.", ex.Message);
        Assert.NotNull(ex.InnerException);
    }

    [Fact]
    public async Task GetPrice_NullAsset_Throws()
    {
        var source = Source(HttpStatusCode.OK, "{}", out _);

        await Assert.ThrowsAsync<ArgumentNullException>(() => source.GetPriceEurAsync(null!, CancellationToken.None));
    }
}
