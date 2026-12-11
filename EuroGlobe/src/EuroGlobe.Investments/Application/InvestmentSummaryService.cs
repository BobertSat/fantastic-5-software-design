using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Investments.Application;

// The investments part of the dashboard (ADR-D001), built from the same reads as the investments API (ADR-I007/I009).
internal sealed class InvestmentSummaryService(IInvestmentService investments) : IInvestmentSummaryService
{
    public async Task<InvestmentSummary> GetSummaryAsync(Guid userId, int historyDays, CancellationToken cancellationToken = default)
    {
        var portfolio = await investments.GetPortfolioAsync(userId, cancellationToken);
        var performance = await investments.GetPerformanceAsync(userId, historyDays, cancellationToken);
        var settings = await investments.GetRoundUpSettingsAsync(userId, cancellationToken);

        return new InvestmentSummary(
            portfolio.ValueEur,
            portfolio.InvestedEur,
            portfolio.ProfitEur,
            portfolio.ProfitPercent,
            portfolio.PricesComplete,
            settings.Enabled,
            portfolio.Holdings.Select(h => new InvestmentAllocation(h.Asset, h.Name, h.ValueEur, h.AllocationPercent)).ToList(),
            performance.Points.Select(p => new InvestmentHistoryPoint(p.Date, p.ValueEur, p.InvestedEur)).ToList(),
            portfolio.RoundUpsInvestedEur);
    }
}
