using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Dashboard;

// "Yield estimate based on market prices" (implementation plan, Should Have): the return of the history so far,
// scaled to a year, and what today's value would become at that rate (ADR-D001).
internal static class YieldEstimator
{
    // Fewer days than this give wild yearly numbers (crypto can move 10 % in a week).
    public const int MinDays = 30;

    // Keeps an extreme short-term move from overflowing; shown as at most +10 000 % a year.
    private const double MaxAnnual = 100.0;

    public static YieldEstimate? Estimate(IReadOnlyList<InvestmentHistoryPoint> history, decimal currentValueEur)
    {
        if (history.Count < 2)
        {
            return null;
        }

        var (start, end) = (history[0], history[^1]);
        var days = end.Date.DayNumber - start.Date.DayNumber;
        // Money the user added meanwhile is not return: €100 + €50 added, now €160 → €10 gained, not €60.
        var netInvested = end.InvestedEur - start.InvestedEur;
        var baseValue = start.ValueEur + netInvested;
        if (days < MinDays || baseValue <= 0)
        {
            return null;
        }

        var periodReturn = (double)((end.ValueEur - baseValue) / baseValue);
        var annual = periodReturn <= -1 ? -1 : Math.Min(Math.Pow(1 + periodReturn, 365.0 / days) - 1, MaxAnnual);

        return new YieldEstimate(
            Math.Round((decimal)annual * 100m, 2),
            Math.Round(currentValueEur * (1m + (decimal)annual), 2),
            days,
            start.Date,
            end.Date);
    }
}
