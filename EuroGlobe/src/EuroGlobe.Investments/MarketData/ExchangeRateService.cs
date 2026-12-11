using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Investments.MarketData;

// The last rate fetched per currency pair, for the whole app (ADR-I012).
public sealed class ExchangeRateCache
{
    internal ConcurrentDictionary<(string Base, string Quote), ExchangeRate> Rates { get; } = new();
}

// Display rates from the ECB source (ADR-I005), like market prices (ADR-I003): a 3 s timeout and the last known rate
// when the source fails. The ECB publishes once a working day, so a rate is reused for an hour instead of calling the
// API on every dashboard load.
public sealed class ExchangeRateService(IFxRateSource source, ExchangeRateCache cache, IClock clock, ILogger<ExchangeRateService> logger)
    : IExchangeRateService
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromHours(1);
    public static readonly TimeSpan MaxFallbackAge = MarketPriceService.MaxFallbackAge;

    internal TimeSpan SourceTimeout { get; init; } = MarketPriceService.SourceTimeout;

    public async Task<ExchangeRate> GetRateAsync(string baseCurrency, string quoteCurrency, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseCurrency);
        ArgumentException.ThrowIfNullOrWhiteSpace(quoteCurrency);
        var key = (baseCurrency.ToUpperInvariant(), quoteCurrency.ToUpperInvariant());
        var now = clock.UtcNow;

        cache.Rates.TryGetValue(key, out var last);
        if (last is not null && now - last.AsOf < FreshFor)
        {
            return last with { IsStale = false };
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(SourceTimeout);

            var rate = await source.GetRateAsync(key.Item1, key.Item2, timeout.Token);
            var fresh = new ExchangeRate(key.Item1, key.Item2, rate, now, false);
            cache.Rates[key] = fresh;
            return fresh;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Exchange rate {Base}/{Quote} could not be fetched; using the last known rate.", key.Item1, key.Item2);
        }

        if (last is null || now - last.AsOf > MaxFallbackAge)
        {
            throw new InvalidOperationException($"No {key.Item1}/{key.Item2} rate is available.");
        }

        return last with { IsStale = true };
    }
}
