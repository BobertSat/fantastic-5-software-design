using System.Text.Json;
using EuroGlobe.Investments.Domain;

namespace EuroGlobe.Investments.MarketData;

// ETF prices from Yahoo Finance's chart endpoint, converted to EUR with the ECB rate (ADR-I005):
// GET v8/finance/chart/SPY?range=1d&interval=1d  ->  {"chart":{"result":[{"meta":{"currency":"USD","regularMarketPrice":728.08,...}}]}}
public sealed class YahooFinancePriceSource(HttpClient http, IFxRateSource fx) : IPriceSource
{
    public const string Api = "Yahoo Finance";

    // The price_quotes.price_eur column holds 8 decimals.
    private const int PriceDecimals = 8;

    public string Name => Api;

    public bool CanHandle(Asset asset) => asset.Type == AssetType.Etf;

    public async Task<decimal> GetPriceEurAsync(Asset asset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);

        var symbol = Uri.EscapeDataString(asset.ExternalId);
        var json = await MarketDataJson.GetAsync(http, $"v8/finance/chart/{symbol}?range=1d&interval=1d", Api, cancellationToken);

        var meta = FirstResultMeta(json);
        var price = MarketDataJson.PositiveNumber(meta, Api, "regularMarketPrice");
        var currency = meta.TryGetProperty("currency", out var c) && c.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(c.GetString())
            ? c.GetString()!
            : asset.QuoteCurrency;

        var rate = await fx.GetRateAsync(currency, "EUR", cancellationToken);

        return Math.Round(price * rate, PriceDecimals);
    }

    private static JsonElement FirstResultMeta(JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Object
            && json.TryGetProperty("chart", out var chart) && chart.ValueKind == JsonValueKind.Object
            && chart.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Array
            && result.GetArrayLength() > 0
            && result[0].ValueKind == JsonValueKind.Object
            && result[0].TryGetProperty("meta", out var meta))
        {
            return meta;
        }

        throw new MarketDataException($"{Api} answer has no 'chart.result[0].meta'.");
    }
}
