using System.Net;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Tests.TestDoubles;

namespace EuroGlobe.Investments.Tests.MarketData;

public class FrankfurterFxRateSourceTests
{
    private const string BaseUrl = "https://frankfurter.test/v1/";

    private static FrankfurterFxRateSource Source(HttpStatusCode status, string body, out StubHttpHandler handler) =>
        new(StubHttpHandler.Client(BaseUrl, status, body, out handler));

    [Fact]
    public async Task GetRate_ReadsTheEcbRate()
    {
        var source = Source(HttpStatusCode.OK, """{"amount":1.0,"base":"USD","date":"2026-12-04","rates":{"EUR":0.92584}}""", out var handler);

        var rate = await source.GetRateAsync("usd", "eur", CancellationToken.None);

        Assert.Equal(0.92584m, rate);
        Assert.Equal(new Uri("https://frankfurter.test/v1/latest?from=USD&to=EUR"), Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task GetRate_SameCurrency_IsOneWithoutARequest()
    {
        var source = Source(HttpStatusCode.OK, "{}", out var handler);

        var rate = await source.GetRateAsync("EUR", "eur", CancellationToken.None);

        Assert.Equal(1m, rate);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("""{"rates":{}}""")]
    [InlineData("""{"rates":{"USD":1.08}}""")]
    [InlineData("""{"message":"not found"}""")]
    public async Task GetRate_AnswerWithoutTheRate_Throws(string body)
    {
        var source = Source(HttpStatusCode.OK, body, out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetRateAsync("USD", "EUR", CancellationToken.None));

        Assert.Contains("rates.EUR", ex.Message);
    }

    [Fact]
    public async Task GetRate_ErrorStatus_Throws()
    {
        var source = Source(HttpStatusCode.NotFound, """{"message":"not found"}""", out _);

        var ex = await Assert.ThrowsAsync<MarketDataException>(() => source.GetRateAsync("XXX", "EUR", CancellationToken.None));

        Assert.Contains("Frankfurter answered 404", ex.Message);
    }

    [Theory]
    [InlineData(null, "EUR")]
    [InlineData("USD", " ")]
    public async Task GetRate_MissingCurrency_Throws(string? from, string? to)
    {
        var source = Source(HttpStatusCode.OK, "{}", out _);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => source.GetRateAsync(from!, to!, CancellationToken.None));
    }
}
