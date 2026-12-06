namespace EuroGlobe.Investments.Domain;

public class PortfolioSnapshot
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public DateOnly Date { get; private set; }
    public decimal ValueEur { get; private set; }
    // Cost basis of what is still held: the chart's "invested" line and the yield.
    public decimal InvestedEur { get; private set; }
    // All money put in minus all money taken out by sales, up to this day. Unlike InvestedEur it doesn't drop by
    // the cost of what was sold, so the gain over a period counts profit taken by a sale (ADR-I010).
    // Negative when sales paid out more than was ever put in.
    public decimal NetInvestedEur { get; private set; }

    public decimal ProfitEur => ValueEur - InvestedEur;

    public decimal YieldPercent => InvestedEur == 0 ? 0 : Math.Round(ProfitEur / InvestedEur * 100, 2);

    public PortfolioSnapshot(Guid userId, DateOnly date, decimal valueEur, decimal investedEur, decimal netInvestedEur)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User id is required.", nameof(userId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(valueEur);
        ArgumentOutOfRangeException.ThrowIfNegative(investedEur);

        Id = Guid.NewGuid();
        UserId = userId;
        Date = date;
        ValueEur = valueEur;
        InvestedEur = investedEur;
        NetInvestedEur = netInvestedEur;
    }
}
