using EuroGlobe.Payments.Transactions;

namespace EuroGlobe.Payments.Tests.Transactions;

public class RoundUpDecoratorTests
{
    [Theory]
    [InlineData(2.40, 0.60, 3.00)]
    [InlineData(0.01, 0.99, 1.00)]
    [InlineData(5.00, 0.00, 5.00)]
    [InlineData(19.99, 0.01, 20.00)]
    public void RoundsUpToTheNextWholeUnit(decimal amount, decimal roundUp, decimal total)
    {
        var tx = new RoundUpDecorator(new BaseTransaction(amount, "EUR", "test"));

        Assert.Equal(amount, tx.Amount);
        Assert.Equal(roundUp, tx.RoundUpAmount);
        Assert.Equal(total, tx.TotalCharge);
    }

    [Fact]
    public void KeepsTheInnerTransactionsCurrencyAndDescription()
    {
        var tx = new RoundUpDecorator(new BaseTransaction(2.40m, "eur", "Card payment: Shop"));

        Assert.Equal("EUR", tx.Currency);
        Assert.Equal("Card payment: Shop", tx.Description);
    }

    [Fact]
    public void BaseTransaction_HasNoRoundUp()
    {
        var tx = new BaseTransaction(2.40m, "EUR", "test");

        Assert.Equal(0m, tx.RoundUpAmount);
        Assert.Equal(2.40m, tx.TotalCharge);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    public void BaseTransaction_RejectsNonPositiveAmounts(decimal amount)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new BaseTransaction(amount, "EUR", "test"));

    [Fact]
    public void BaseTransaction_RejectsMoreThanTwoDecimals()
        => Assert.Throws<ArgumentException>(() => new BaseTransaction(1.234m, "EUR", "test"));
}
