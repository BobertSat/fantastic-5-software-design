namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// Reference exchange rates for display, e.g. "EUR/USD: 1.08" in the SCR-05 header (ADR-I012). Implemented by the
/// Investments module from the European Central Bank's daily rates (ADR-I005). Not for converting money in payments.
/// </summary>
public interface IExchangeRateService
{
    /// <summary>How many <paramref name="quoteCurrency"/> one <paramref name="baseCurrency"/> is worth.</summary>
    /// <exception cref="InvalidOperationException">No rate could be fetched and none is known yet.</exception>
    Task<ExchangeRate> GetRateAsync(string baseCurrency, string quoteCurrency, CancellationToken cancellationToken = default);
}

/// <param name="Rate">1 <paramref name="Base"/> = <paramref name="Rate"/> <paramref name="Quote"/> (EUR/USD 1.08: 1 EUR = 1.08 USD).</param>
/// <param name="AsOf">When the rate was fetched.</param>
/// <param name="IsStale">True when the source didn't answer and this is the last known rate.</param>
public sealed record ExchangeRate(string Base, string Quote, decimal Rate, DateTimeOffset AsOf, bool IsStale);
