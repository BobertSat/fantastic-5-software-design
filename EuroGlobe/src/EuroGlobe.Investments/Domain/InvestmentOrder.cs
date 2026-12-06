namespace EuroGlobe.Investments.Domain;

public class InvestmentOrder
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string AssetSymbol { get; private set; }
    public OrderSide Side { get; private set; }
    // Buy: the EUR paid. Sell: the EUR paid out.
    public decimal AmountEur { get; private set; }
    public decimal PriceEur { get; private set; }
    public decimal Units { get; private set; }
    public OrderSource Source { get; private set; }
    public Guid? SourceTransactionId { get; private set; }
    public DateTimeOffset ExecutedAt { get; private set; }

    private InvestmentOrder(Guid userId, string assetSymbol, OrderSide side, decimal amountEur, decimal priceEur, decimal units, OrderSource source, Guid? sourceTransactionId, DateTimeOffset executedAt)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User id is required.", nameof(userId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(assetSymbol);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountEur);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(priceEur);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(units);

        Id = Guid.NewGuid();
        UserId = userId;
        AssetSymbol = assetSymbol.ToUpperInvariant();
        Side = side;
        AmountEur = amountEur;
        PriceEur = priceEur;
        Units = units;
        Source = source;
        SourceTransactionId = sourceTransactionId;
        ExecutedAt = executedAt;
    }

    public static InvestmentOrder CreateRoundUp(Guid userId, Guid transactionId, string assetSymbol, decimal amountEur, decimal priceEur, DateTimeOffset now)
    {
        if (transactionId == Guid.Empty)
        {
            throw new ArgumentException("Round-up order requires a transaction id.", nameof(transactionId));
        }

        return Purchase(userId, assetSymbol, amountEur, priceEur, OrderSource.RoundUp, transactionId, now);
    }

    public static InvestmentOrder CreateManual(Guid userId, string assetSymbol, decimal amountEur, decimal priceEur, DateTimeOffset now)
    {
        return Purchase(userId, assetSymbol, amountEur, priceEur, OrderSource.Manual, null, now);
    }

    // The payout is rounded down to whole cents, so the bank never pays more than the units are worth.
    public static InvestmentOrder CreateSale(Guid userId, string assetSymbol, decimal units, decimal priceEur, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(units);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(priceEur);

        return new InvestmentOrder(userId, assetSymbol, OrderSide.Sell, SaleProceeds(units, priceEur), priceEur, units, OrderSource.Manual, null, now);
    }

    public static decimal SaleProceeds(decimal units, decimal priceEur) => Math.Round(units * priceEur, 2, MidpointRounding.ToZero);

    private static InvestmentOrder Purchase(Guid userId, string assetSymbol, decimal amountEur, decimal priceEur, OrderSource source, Guid? transactionId, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountEur);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(priceEur);

        return new InvestmentOrder(userId, assetSymbol, OrderSide.Buy, amountEur, priceEur, Math.Round(amountEur / priceEur, 10), source, transactionId, now);
    }
}
