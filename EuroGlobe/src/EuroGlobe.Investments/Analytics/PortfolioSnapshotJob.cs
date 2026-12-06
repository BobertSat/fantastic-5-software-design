using EuroGlobe.Contracts.Jobs;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Investments.Analytics;

// Once a day, stores every portfolio's value and invested amount, so the app can draw its history (ADR-I009).
// Idempotent: a user who already has today's snapshot is skipped, so a re-run or a caught-up run adds nothing new.
internal sealed class PortfolioSnapshotJob(
    InvestmentsDbContext db,
    IMarketPriceService prices,
    ILogger<PortfolioSnapshotJob> logger) : IRecurringJob
{
    internal const int BatchSize = 100;

    public string Name => "investment-snapshots";

    // 22:00 UTC is midnight in Vilnius (EET) in winter and 01:00 in summer: after the European trading day.
    public JobSchedule Schedule => JobSchedule.DailyAt(new TimeOnly(22, 0));

    public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        var today = context.Clock.Today;
        // One price call per asset per run, not per user.
        var priceCache = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
        // Saved users drop out of the query (they have today's snapshot); skipped ones are excluded here,
        // so every batch is new work and the loop ends.
        var skipped = new List<Guid>();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = await db.Portfolios.AsNoTracking()
                .Include(p => p.Holdings)
                .Where(p => !db.Snapshots.Any(s => s.UserId == p.UserId && s.Date == today) && !skipped.Contains(p.UserId))
                .OrderBy(p => p.UserId)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                return;
            }

            var netInvested = await NetInvestedAsync(batch.Select(p => p.UserId).ToList(), cancellationToken);
            foreach (var portfolio in batch)
            {
                var snapshot = await SnapshotAsync(portfolio, today, netInvested.GetValueOrDefault(portfolio.UserId), priceCache, cancellationToken);
                if (snapshot is null)
                {
                    skipped.Add(portfolio.UserId);
                    context.ReportFailed();
                }
                else if (snapshot.InvestedEur == 0 && snapshot.ValueEur == 0)
                {
                    // Everything sold: nothing to chart.
                    skipped.Add(portfolio.UserId);
                }
                else
                {
                    db.Snapshots.Add(snapshot);
                    context.ReportProcessed();
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }
    }

    // Per user: every buy (manual and round-up) minus every sale's payout, so far.
    private Task<Dictionary<Guid, decimal>> NetInvestedAsync(List<Guid> userIds, CancellationToken cancellationToken) =>
        db.Orders.AsNoTracking()
            .Where(o => userIds.Contains(o.UserId))
            .GroupBy(o => o.UserId)
            .Select(g => new { UserId = g.Key, Net = g.Sum(o => o.Side == OrderSide.Sell ? -o.AmountEur : o.AmountEur) })
            .ToDictionaryAsync(x => x.UserId, x => x.Net, cancellationToken);

    // Null when a price is missing: a wrong value would be worse than a gap in the chart.
    private async Task<PortfolioSnapshot?> SnapshotAsync(
        InvestmentPortfolio portfolio, DateOnly today, decimal netInvested, Dictionary<string, decimal?> priceCache, CancellationToken cancellationToken)
    {
        var value = 0m;
        foreach (var holding in portfolio.Holdings.Where(h => h.Units > 0))
        {
            var price = await PriceAsync(holding.AssetSymbol, priceCache, cancellationToken);
            if (price is null)
            {
                logger.LogWarning("No price for {Asset}; no snapshot for user {UserId} on {Date}.", holding.AssetSymbol, portfolio.UserId, today);
                return null;
            }

            value += holding.CurrentValue(price.Value);
        }

        return new PortfolioSnapshot(portfolio.UserId, today, value, portfolio.TotalInvestedEur, netInvested);
    }

    // A stale price is fine here: it is the best known value for the day (ADR-I003).
    private async Task<decimal?> PriceAsync(string symbol, Dictionary<string, decimal?> priceCache, CancellationToken cancellationToken)
    {
        if (!priceCache.TryGetValue(symbol, out var price))
        {
            try
            {
                price = (await prices.GetCurrentPriceAsync(symbol, cancellationToken)).PriceEur;
            }
            catch (PriceUnavailableException)
            {
                price = null;
            }

            priceCache[symbol] = price;
        }

        return price;
    }
}
