using EuroGlobe.Investments.Domain;

namespace EuroGlobe.Investments.Tests.Domain;

public class RoundUpReceiptTests
{
    private static readonly DateTimeOffset Now = TestSupport.Now;
    private static readonly Guid TransactionId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    private static RoundUpReceipt Pending() => RoundUpReceipt.Claim(TransactionId, UserId, 0.60m, 1.80m, Now);

    [Fact]
    public void Claim_StartsPending()
    {
        var receipt = Pending();

        Assert.Equal((TransactionId, UserId, 0.60m, 1.80m, RoundUpStatus.Pending, (string?)null, (Guid?)null, Now, Now),
            (receipt.TransactionId, receipt.UserId, receipt.RoundedAmountEur, receipt.AmountEur, receipt.Status,
                receipt.ReasonCode, receipt.AccountId, receipt.CreatedAt, receipt.UpdatedAt));
    }

    [Fact]
    public void Claim_MissingIds_Throws()
    {
        Assert.Throws<ArgumentException>(() => RoundUpReceipt.Claim(Guid.Empty, UserId, 0.60m, 0.60m, Now));
        Assert.Throws<ArgumentException>(() => RoundUpReceipt.Claim(TransactionId, Guid.Empty, 0.60m, 0.60m, Now));
    }

    [Theory]
    [InlineData(0, 0.60)]
    [InlineData(0.60, 0)]
    [InlineData(-0.60, 0.60)]
    public void Claim_NonPositiveAmount_Throws(decimal rounded, decimal amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundUpReceipt.Claim(TransactionId, UserId, rounded, amount, Now));
    }

    [Fact]
    public void ChargedThenCompleted_RecordsTheAccount()
    {
        var receipt = Pending();
        var accountId = Guid.NewGuid();

        receipt.MarkCharged(accountId, Now.AddSeconds(1));
        receipt.MarkCompleted(Now.AddSeconds(2));

        Assert.Equal((RoundUpStatus.Completed, (Guid?)accountId, Now.AddSeconds(2)), (receipt.Status, receipt.AccountId, receipt.UpdatedAt));
    }

    [Fact]
    public void MarkCharged_WithoutAccount_Throws()
    {
        Assert.Throws<ArgumentException>(() => Pending().MarkCharged(Guid.Empty, Now));
    }

    [Fact]
    public void Skipped_And_Failed_KeepTheReason()
    {
        var skipped = Pending();
        var failed = RoundUpReceipt.Claim(Guid.NewGuid(), UserId, 0.60m, 0.60m, Now);

        skipped.MarkSkipped("INSUFFICIENT_FUNDS", Now);
        failed.MarkFailed("PRICE_UNAVAILABLE", Now);

        Assert.Equal((RoundUpStatus.Skipped, "INSUFFICIENT_FUNDS"), (skipped.Status, skipped.ReasonCode));
        Assert.Equal((RoundUpStatus.Failed, "PRICE_UNAVAILABLE"), (failed.Status, failed.ReasonCode));
    }

    [Fact]
    public void InvestingFailed_StaysChargedWithTheReason_AndCanStillComplete()
    {
        var receipt = Pending();
        receipt.MarkCharged(Guid.NewGuid(), Now);

        receipt.MarkInvestingFailed("INVESTING_FAILED", Now);
        Assert.Equal((RoundUpStatus.Charged, "INVESTING_FAILED"), (receipt.Status, receipt.ReasonCode));

        receipt.MarkCompleted(Now);
        Assert.Equal((RoundUpStatus.Completed, (string?)null), (receipt.Status, receipt.ReasonCode));
    }

    [Fact]
    public void InvalidTransitions_Throw()
    {
        var pending = Pending();
        Assert.Throws<InvalidOperationException>(() => pending.MarkCompleted(Now));
        Assert.Throws<InvalidOperationException>(() => pending.MarkInvestingFailed("X", Now));

        var charged = Pending();
        charged.MarkCharged(Guid.NewGuid(), Now);
        Assert.Throws<InvalidOperationException>(() => charged.MarkCharged(Guid.NewGuid(), Now));
        Assert.Throws<InvalidOperationException>(() => charged.MarkSkipped("X", Now));
        Assert.Throws<InvalidOperationException>(() => charged.MarkFailed("X", Now));

        var skipped = Pending();
        skipped.MarkSkipped("X", Now);
        Assert.Throws<InvalidOperationException>(() => skipped.MarkCharged(Guid.NewGuid(), Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("A_REASON_CODE_THAT_IS_LONGER_THAN_FORTY_CHARS")]
    public void InvalidReasonCode_Throws(string? code)
    {
        Assert.ThrowsAny<ArgumentException>(() => Pending().MarkSkipped(code!, Now));
    }
}
