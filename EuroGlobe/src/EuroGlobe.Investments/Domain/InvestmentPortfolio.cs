namespace EuroGlobe.Investments.Domain;

public class InvestmentPortfolio
{
    private readonly List<Holding> _holdings = [];
    private readonly HashSet<(Guid TransactionId, string Asset)> _appliedRoundUps = [];

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public IReadOnlyList<Holding> Holdings => _holdings.AsReadOnly();

    public decimal TotalInvestedEur => _holdings.Sum(h => h.CostBasisEur);

    public InvestmentPortfolio(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User id is required.", nameof(userId));
        }

        Id = Guid.NewGuid();
        UserId = userId;
    }

    public Holding? FindHolding(string assetSymbol)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetSymbol);

        var symbol = assetSymbol.ToUpperInvariant();

        return _holdings.FirstOrDefault(h => h.AssetSymbol == symbol);
    }

    public void ApplyOrder(InvestmentOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (order.UserId != UserId)
        {
            throw new ArgumentException("Order belongs to a different user.", nameof(order));
        }

        if (order.Side != OrderSide.Buy)
        {
            throw new ArgumentException("Only buy orders add units; a sale goes through Sell.", nameof(order));
        }

        // A replayed PaymentCompleted creates new orders, so de-duplicate by transaction and asset.
        // This set is empty again after the portfolio is reloaded from the database; there the unique
        // (source_transaction_id, asset_symbol) index on orders stops a replay instead (ADR-I004).
        if (order.SourceTransactionId is Guid transactionId && !_appliedRoundUps.Add((transactionId, order.AssetSymbol)))
        {
            return;
        }

        var holding = FindHolding(order.AssetSymbol);

        if (holding is null)
        {
            holding = new Holding(UserId, order.AssetSymbol);
            _holdings.Add(holding);
        }

        holding.AddPurchase(order);
    }

    // Returns the cost basis that left with the units.
    public decimal Sell(string assetSymbol, decimal units)
    {
        var holding = FindHolding(assetSymbol) ?? throw new InvalidOperationException($"No holding for asset {assetSymbol}.");

        return holding.Sell(units);
    }

    public void UndoSell(string assetSymbol, decimal units, decimal costBasisEur)
    {
        var holding = FindHolding(assetSymbol) ?? throw new InvalidOperationException($"No holding for asset {assetSymbol}.");

        holding.UndoSell(units, costBasisEur);
    }
}