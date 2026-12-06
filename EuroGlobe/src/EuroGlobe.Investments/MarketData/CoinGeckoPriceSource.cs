using EuroGlobe.Investments.Domain;

namespace EuroGlobe.Investments.MarketData;

// Crypto prices in EUR from CoinGecko's free "simple price" endpoint (ADR-I005):
// GET simple/price?ids=bitcoin&vs_currencies=eur  ->  {"bitcoin":{"eur":38909}}
public sealed class CoinGeckoPriceSource(HttpClient http) : IPriceSource
{
    public const string Api = "CoinGecko";

    // CoinGecko's header for the optional free demo key (MarketDataOptions.CoinGeckoApiKey).
    public const string ApiKeyHeader = "x-cg-demo-api-key";

    public string Name => Api;

    public bool CanHandle(Asset asset) => asset.Type == AssetType.Crypto;

    public async Task<decimal> GetPriceEurAsync(Asset asset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);

        var id = Uri.EscapeDataString(asset.ExternalId);
        var json = await MarketDataJson.GetAsync(http, $"simple/price?ids={id}&vs_currencies=eur", Api, cancellationToken);

        return MarketDataJson.PositiveNumber(json, Api, asset.ExternalId, "eur");
    }
}
