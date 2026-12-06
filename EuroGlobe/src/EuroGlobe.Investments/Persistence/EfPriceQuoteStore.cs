using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Investments.Persistence;

// Keeps every fetched quote, so the last known price survives a restart (ADR-I003) and the history can feed charts.
internal sealed class EfPriceQuoteStore(InvestmentsDbContext db) : IPriceQuoteStore
{
    public async Task SaveAsync(PriceQuote quote, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(quote);

        db.PriceQuotes.Add(quote);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<PriceQuote?> GetLatestAsync(string assetSymbol, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetSymbol);

        var symbol = assetSymbol.ToUpperInvariant();

        return db.PriceQuotes
            .AsNoTracking()
            .Where(q => q.AssetSymbol == symbol)
            .OrderByDescending(q => q.FetchedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
