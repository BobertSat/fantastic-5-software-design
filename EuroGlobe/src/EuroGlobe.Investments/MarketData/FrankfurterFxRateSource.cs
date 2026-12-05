namespace EuroGlobe.Investments.MarketData;

// The European Central Bank's daily reference rates through the free Frankfurter API (ADR-I005):
// GET latest?from=USD&to=EUR  ->  {"amount":1.0,"base":"USD","date":"2026-12-04","rates":{"EUR":0.92584}}
public sealed class FrankfurterFxRateSource(HttpClient http) : IFxRateSource
{
    public const string Api = "Frankfurter";

    public async Task<decimal> GetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);

        from = from.ToUpperInvariant();
        to = to.ToUpperInvariant();

        if (from == to)
        {
            return 1m;
        }

        var url = $"latest?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}";
        var json = await MarketDataJson.GetAsync(http, url, Api, cancellationToken);

        return MarketDataJson.PositiveNumber(json, Api, "rates", to);
    }
}
