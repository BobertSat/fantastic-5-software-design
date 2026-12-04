using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Domain;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Investments.MarketData;

public sealed class MarketPriceService : IMarketPriceService
{
    public static readonly TimeSpan SourceTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan MaxFallbackAge = TimeSpan.FromHours(24);

    private readonly IAssetCatalog _catalog;
    private readonly IEnumerable<IPriceSource> _sources;
    private readonly IPriceQuoteStore _store;
    private readonly IClock _clock;
    private readonly ILogger<MarketPriceService> _logger;
    private readonly TimeSpan _sourceTimeout;

    public MarketPriceService(IAssetCatalog catalog, IEnumerable<IPriceSource> sources, IPriceQuoteStore store, IClock clock,
        ILogger<MarketPriceService> logger, TimeSpan? sourceTimeout = null)
    {
        _catalog = catalog;
        _sources = sources;
        _store = store;
        _clock = clock;
        _logger = logger;
        _sourceTimeout = sourceTimeout ?? SourceTimeout;
    }

    public async Task<MarketPrice> GetCurrentPriceAsync(string assetSymbol, CancellationToken cancellationToken = default)
    {
        var asset = _catalog.Find(assetSymbol)
            ?? throw new ArgumentException($"Unknown asset {assetSymbol}.", nameof(assetSymbol));

        var source = _sources.FirstOrDefault(s => s.CanHandle(asset));

        if (source is not null)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(_sourceTimeout);

                var price = await source.GetPriceEurAsync(asset, timeout.Token);
                var quote = new PriceQuote(asset.Symbol, price, _clock.UtcNow, source.Name);

                await _store.SaveAsync(quote, cancellationToken);

                return new MarketPrice(quote.AssetSymbol, quote.PriceEur, quote.FetchedAt, quote.Source, false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Price source {Source} failed for {Asset}; using the last known price.", source.Name, asset.Symbol);
            }
        }

        var last = await _store.GetLatestAsync(asset.Symbol, cancellationToken);
        if (last is null || last.IsStale(_clock.UtcNow, MaxFallbackAge))
        {
            throw new PriceUnavailableException(asset.Symbol);
        }

        return new MarketPrice(last.AssetSymbol, last.PriceEur, last.FetchedAt, last.Source, true);
    }
}