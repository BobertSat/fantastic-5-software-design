using EuroGlobe.Investments.MarketData;

namespace EuroGlobe.Investments.Tests.TestDoubles;

internal sealed class FakeFxRateSource(decimal rate) : IFxRateSource
{
    public List<(string From, string To)> Calls { get; } = [];

    public Task<decimal> GetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        Calls.Add((from, to));
        return Task.FromResult(from == to ? 1m : rate);
    }
}
