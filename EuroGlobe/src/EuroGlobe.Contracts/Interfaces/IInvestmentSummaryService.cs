namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// A user's investments in one call, for the dashboard (ADR-D001). Implemented by the Investments module, so the
/// Dashboard module never sees its database or domain types.
/// </summary>
public interface IInvestmentSummaryService
{
    /// <param name="historyDays">How many days of daily history to include (1–365).</param>
    Task<InvestmentSummary> GetSummaryAsync(Guid userId, int historyDays, CancellationToken cancellationToken = default);
}

/// <summary>Money in EUR. <see cref="PricesComplete"/> is false when a holding has no price; its value is then null.</summary>
/// <param name="RoundUpsInvestedEur">All money ever invested through card round-ups (SCR-05 "Total Saved via Round-Ups"),
/// also what was sold since (ADR-I011).</param>
public sealed record InvestmentSummary(
    decimal ValueEur,
    decimal InvestedEur,
    decimal ProfitEur,
    decimal ProfitPercent,
    bool PricesComplete,
    bool RoundUpsEnabled,
    IReadOnlyList<InvestmentAllocation> Allocations,
    IReadOnlyList<InvestmentHistoryPoint> History,
    decimal RoundUpsInvestedEur);

public sealed record InvestmentAllocation(string Asset, string Name, decimal? ValueEur, decimal? Percent);

/// <summary>One day of the portfolio's history (oldest first).</summary>
public sealed record InvestmentHistoryPoint(DateOnly Date, decimal ValueEur, decimal InvestedEur);
