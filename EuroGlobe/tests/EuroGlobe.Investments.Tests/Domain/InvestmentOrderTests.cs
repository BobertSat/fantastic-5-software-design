using EuroGlobe.Investments.Domain;

namespace EuroGlobe.Investments.Tests.Domain;

public class InvestmentOrderTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid TransactionId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateRoundUp_CalculatesUnitsFromAmountAndPrice()
    {
        var order = InvestmentOrder.CreateRoundUp(UserId, TransactionId, "BTC", 0.60m, 80000m, Now);

        Assert.Equal(0.0000075m, order.Units);
        Assert.Equal(OrderSource.RoundUp, order.Source);
        Assert.Equal(TransactionId, order.SourceTransactionId);
        Assert.Equal(Now, order.ExecutedAt);
    }

    [Fact]
    public void CreateRoundUp_WithEmptyTransactionId_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            InvestmentOrder.CreateRoundUp(UserId, Guid.Empty, "BTC", 0.60m, 80000m, Now));
    }

    [Fact]
    public void CreateManual_HasNoTransactionId()
    {
        var order = InvestmentOrder.CreateManual(UserId, "SPY", 50m, 500m, Now);

        Assert.Equal(OrderSource.Manual, order.Source);
        Assert.Null(order.SourceTransactionId);
        Assert.Equal(0.1m, order.Units);
    }

    [Fact]
    public void Create_UppercasesSymbol()
    {
        var order = InvestmentOrder.CreateManual(UserId, "btc", 10m, 80000m, Now);

        Assert.Equal("BTC", order.AssetSymbol);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Create_WithNonPositiveAmount_Throws(decimal amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            InvestmentOrder.CreateManual(UserId, "BTC", amount, 80000m, Now));
    }

    [Fact]
    public void Create_WithNonPositivePrice_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            InvestmentOrder.CreateManual(UserId, "BTC", 10m, 0m, Now));
    }

    [Fact]
    public void Create_WithEmptyUserId_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            InvestmentOrder.CreateManual(Guid.Empty, "BTC", 10m, 80000m, Now));
    }

    [Fact]
    public void Create_WithBlankSymbol_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            InvestmentOrder.CreateManual(UserId, "   ", 10m, 80000m, Now));
    }

    [Fact]
    public void Buys_AreBuySide()
    {
        Assert.Equal(OrderSide.Buy, InvestmentOrder.CreateManual(UserId, "BTC", 10m, 80000m, Now).Side);
        Assert.Equal(OrderSide.Buy, InvestmentOrder.CreateRoundUp(UserId, TransactionId, "BTC", 0.60m, 80000m, Now).Side);
    }

    [Fact]
    public void CreateSale_KeepsTheUnitsAndPaysOutRoundedDown()
    {
        var order = InvestmentOrder.CreateSale(UserId, "btc", 0.00012345m, 80000m, Now);

        Assert.Equal((OrderSide.Sell, "BTC", 0.00012345m, 9.87m, OrderSource.Manual, (Guid?)null),
            (order.Side, order.AssetSymbol, order.Units, order.AmountEur, order.Source, order.SourceTransactionId));
    }

    [Theory]
    [InlineData(0, 80000)]
    [InlineData(-1, 80000)]
    [InlineData(0.001, 0)]
    [InlineData(0.0000001, 80000)] // worth 0.008 EUR: nothing to pay out
    public void CreateSale_NothingToPayOut_Throws(decimal units, decimal price)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InvestmentOrder.CreateSale(UserId, "BTC", units, price, Now));
    }
}
