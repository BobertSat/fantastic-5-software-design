namespace EuroGlobe.Investments.MarketData;

// Converts a price quoted in another currency (SPY is in USD) to EUR.
public interface IFxRateSource
{
    // How many units of "to" one unit of "from" is worth, e.g. USD -> EUR = 0.92584.
    Task<decimal> GetRateAsync(string from, string to, CancellationToken cancellationToken);
}
