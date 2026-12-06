using EuroGlobe.Investments.MarketData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Investments.Tests.MarketData;

public class MarketDataRegistrationTests
{
    private const string KeySetting = "Investments:MarketData:CoinGeckoApiKey";

    private static HttpClient NamedClient(ServiceProvider provider, string name) =>
        provider.GetRequiredService<IHttpClientFactory>().CreateClient(name);

    [Fact]
    public void Options_Defaults_ArePublicHttpsEndpointsWithoutKey()
    {
        using var provider = TestSupport.BuildModule();

        var options = provider.GetRequiredService<IOptions<MarketDataOptions>>().Value;

        Assert.Equal(
            ("https://api.coingecko.com/api/v3/", "", "https://query1.finance.yahoo.com/", "https://api.frankfurter.dev/v1/"),
            (options.CoinGeckoBaseUrl, options.CoinGeckoApiKey, options.YahooFinanceBaseUrl, options.FrankfurterBaseUrl));
    }

    [Theory]
    [InlineData("CoinGeckoBaseUrl", "http://api.coingecko.com/api/v3/")]
    [InlineData("YahooFinanceBaseUrl", "https://query1.finance.yahoo.com")]
    [InlineData("FrankfurterBaseUrl", "api.frankfurter.dev/v1/")]
    [InlineData("FrankfurterBaseUrl", "ftp://api.frankfurter.dev/v1/")]
    public void Options_InvalidUrl_IsRejectedAtStartup(string field, string value)
    {
        using var provider = TestSupport.BuildModule(($"Investments:MarketData:{field}", value));

        var ex = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<MarketDataOptions>>().Value);

        Assert.Equal($"Investments:MarketData:{field} must be an absolute https URL ending with '/'.", Assert.Single(ex.Failures));
    }

    [Fact]
    public void Sources_AreCoinGeckoThenYahooWithTheEcbRate()
    {
        using var provider = TestSupport.BuildModule();

        Assert.Equal(
            [typeof(CoinGeckoPriceSource), typeof(YahooFinancePriceSource)],
            provider.GetServices<IPriceSource>().Select(s => s.GetType()));
        Assert.IsType<FrankfurterFxRateSource>(provider.GetRequiredService<IFxRateSource>());
    }

    [Theory]
    [InlineData(nameof(CoinGeckoPriceSource), "https://api.coingecko.com/api/v3/")]
    [InlineData(nameof(YahooFinancePriceSource), "https://query1.finance.yahoo.com/")]
    [InlineData(nameof(IFxRateSource), "https://api.frankfurter.dev/v1/")]
    public void Clients_UseTheConfiguredBaseUrlUserAgentAndTimeout(string client, string baseUrl)
    {
        using var provider = TestSupport.BuildModule();

        var http = NamedClient(provider, client);

        Assert.Equal(new Uri(baseUrl), http.BaseAddress);
        Assert.Equal(MarketDataOptions.UserAgent, http.DefaultRequestHeaders.UserAgent.ToString());
        Assert.Equal(TimeSpan.FromSeconds(10), http.Timeout);
    }

    [Fact]
    public void CoinGecko_WithoutKey_SendsNoKeyHeader()
    {
        using var provider = TestSupport.BuildModule();

        Assert.False(NamedClient(provider, nameof(CoinGeckoPriceSource)).DefaultRequestHeaders.Contains(CoinGeckoPriceSource.ApiKeyHeader));
    }

    [Fact]
    public void CoinGecko_WithKey_SendsItOnlyToCoinGeckoAsAHeader()
    {
        using var provider = TestSupport.BuildModule((KeySetting, "CG-test-key"));

        Assert.Equal(["CG-test-key"], NamedClient(provider, nameof(CoinGeckoPriceSource)).DefaultRequestHeaders.GetValues(CoinGeckoPriceSource.ApiKeyHeader));
        Assert.False(NamedClient(provider, nameof(YahooFinancePriceSource)).DefaultRequestHeaders.Contains(CoinGeckoPriceSource.ApiKeyHeader));
        Assert.False(NamedClient(provider, nameof(IFxRateSource)).DefaultRequestHeaders.Contains(CoinGeckoPriceSource.ApiKeyHeader));
    }

    [Fact]
    public void AddInvestmentsModule_CalledTwice_AddsSourcesAndHeadersOnce()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = TestSupport.Configuration((KeySetting, "CG-test-key"));
        services.AddInvestmentsModule(configuration);
        services.AddInvestmentsModule(configuration);
        using var provider = services.BuildServiceProvider();

        var http = NamedClient(provider, nameof(CoinGeckoPriceSource));

        Assert.Equal(2, provider.GetServices<IPriceSource>().Count());
        Assert.Single(http.DefaultRequestHeaders.GetValues(CoinGeckoPriceSource.ApiKeyHeader));
        Assert.Equal(MarketDataOptions.UserAgent, http.DefaultRequestHeaders.UserAgent.ToString());
    }
}
