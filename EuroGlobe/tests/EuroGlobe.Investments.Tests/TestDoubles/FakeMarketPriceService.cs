using System.Collections.Concurrent;
using EuroGlobe.Investments.MarketData;

namespace EuroGlobe.Investments.Tests.TestDoubles;

internal sealed class FakeMarketPriceService : IMarketPriceService
{
    public ConcurrentDictionary<string, decimal> Prices { get; } = new() { ["BTC"] = 40000m, ["SPY"] = 500m };

    public ConcurrentQueue<string> Calls { get; } = new();

    // Assets whose price comes back as a stale fallback (ADR-I003).
    public ConcurrentDictionary<string, bool> Stale { get; } = new();

    public Task<MarketPrice> GetCurrentPriceAsync(string assetSymbol, CancellationToken cancellationToken = default)
    {
        Calls.Enqueue(assetSymbol);

        if (!Prices.TryGetValue(assetSymbol, out var price))
        {
            throw new PriceUnavailableException(assetSymbol);
        }

        return Task.FromResult(new MarketPrice(assetSymbol, price, TestSupport.Now, "Fake", Stale.ContainsKey(assetSymbol)));
    }
}
