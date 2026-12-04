using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;

namespace EuroGlobe.Investments.Tests.TestDoubles;

internal sealed class FakePriceSource(AssetType handles, decimal price) : IPriceSource
{
    public decimal Price { get; set; } = price;
    public bool Fail { get; set; }
    public TimeSpan Delay { get; set; }
    public int Calls { get; private set; }
    public string Name => "Fake";
    public bool CanHandle(Asset asset) => asset.Type == handles;

    public async Task<decimal> GetPriceEurAsync(Asset asset, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls++;
        await Task.Delay(Delay, cancellationToken);
        if (Fail)
        {
            throw new HttpRequestException("Source down");
        }

        return Price;
    }
}