using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.RoundUps;
using EuroGlobe.Investments.Tests.Postgres;

namespace EuroGlobe.Investments.Tests.RoundUps;

// Acceptance criteria for the card round-up (ADR-I001, ADR-I006; #19: Payments charges only the purchase).
[Collection(PostgresCollection.Name)]
public sealed class RoundUpInvestorTests(PostgresFixture postgres)
{
    private static readonly Guid Jonas = Guid.NewGuid();

    private async Task<RoundUpHarness> HarnessAsync() => RoundUpHarness.Create(await postgres.CreateDatabaseAsync());

    [Fact]
    public async Task Coffee240_DefaultSettings_ChargesSixtyCentsOnceAndBuysBitcoin()
    {
        await using var h = await HarnessAsync();
        var account = h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        var debit = Assert.Single(h.Accounts.Debits);
        Assert.Equal(account.Id, debit.AccountId);
        Assert.Equal(payment.TransactionId, debit.Reference);
        Assert.Equal(new LedgerLine(0.60m, LedgerEntryType.RoundUp, RoundUpInvestor.LedgerDescription), Assert.Single(debit.Lines));
        var order = Assert.Single(await h.OrdersAsync());
        Assert.Equal(("BTC", 0.60m, 40000m, 0.000015m, OrderSource.RoundUp, (Guid?)payment.TransactionId),
            (order.AssetSymbol, order.AmountEur, order.PriceEur, order.Units, order.Source, order.SourceTransactionId));
        var holding = Assert.Single((await h.PortfolioAsync(Jonas))!.Holdings);
        Assert.Equal((0.000015m, 0.60m), (holding.Units, holding.CostBasisEur));
        var receipt = (await h.ReceiptAsync(payment.TransactionId))!;
        Assert.Equal((RoundUpStatus.Completed, 0.60m, 0.60m, (Guid?)account.Id, (string?)null),
            (receipt.Status, receipt.RoundedAmountEur, receipt.AmountEur, receipt.AccountId, receipt.ReasonCode));
        var audit = Assert.Single(h.Audit.Entries);
        Assert.Equal((Jonas, "ROUND_UP_INVESTED", "RoundUp", payment.TransactionId.ToString(), "0.60 EUR: BTC 0.60"),
            (audit.UserId!.Value, audit.Action, audit.EntityType, audit.EntityId, audit.Details));
    }

    [Fact]
    public async Task Multiplier3_With70And30Split_ChargesOnceAndBuysBoth()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas, 3, new AssetAllocation("BTC", 70m), new AssetAllocation("SPY", 30m));

        await h.InvestAsync(RoundUpHarness.Payment(Jonas));

        Assert.Equal(1.80m, Assert.Single(Assert.Single(h.Accounts.Debits).Lines).Amount);
        var orders = await h.OrdersAsync();
        Assert.Equal([("BTC", 1.26m), ("SPY", 0.54m)], orders.Select(o => (o.AssetSymbol, o.AmountEur)));
        Assert.Equal(1.80m, (await h.PortfolioAsync(Jonas))!.TotalInvestedEur);
    }

    [Theory]
    [InlineData(5.00, 0.00, "EUR")]
    [InlineData(2.40, 0.60, "USD")]
    public async Task WholeEuroOrNonEuroPayment_DoesNothing(decimal amount, decimal roundedAmount, string currency)
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);

        await h.InvestAsync(RoundUpHarness.Payment(Jonas, amount, roundedAmount, currency));

        Assert.Equal(0, h.Accounts.DebitCalls);
        Assert.Empty(await h.ReceiptsAsync());
    }

    [Fact]
    public async Task RoundUpsNeverTurnedOn_TakesNoMoneyAndCallsNoPriceApi()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);

        await h.InvestAsync(RoundUpHarness.Payment(Jonas));

        Assert.Equal(0, h.Accounts.DebitCalls);
        Assert.Empty(h.Prices.Calls);
        Assert.Empty(await h.ReceiptsAsync());
    }

    [Fact]
    public async Task RoundUpsTurnedOff_TakesNoMoney()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.DisableAsync(Jonas);

        await h.InvestAsync(RoundUpHarness.Payment(Jonas));

        Assert.Equal(0, h.Accounts.DebitCalls);
        Assert.Empty(await h.ReceiptsAsync());
    }

    [Fact]
    public async Task SameEventTwice_ChargesAndInvestsOnce()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);
        await h.InvestAsync(payment);

        Assert.Single(h.Accounts.Debits);
        Assert.Single(await h.OrdersAsync());
        Assert.Equal(0.000015m, Assert.Single((await h.PortfolioAsync(Jonas))!.Holdings).Units);
    }

    [Fact]
    public async Task SameEventTwiceInParallel_ChargesOnce()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        var payment = RoundUpHarness.Payment(Jonas);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => h.InvestAsync(payment)));

        Assert.Single(h.Accounts.Debits);
        Assert.Single(await h.OrdersAsync());
    }

    [Fact]
    public async Task ManyPaymentsOfOneUserInParallel_AreAllInvestedWithoutLosingUnits()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => h.InvestAsync(RoundUpHarness.Payment(Jonas))));

        Assert.Equal(6, h.Accounts.Debits.Count);
        Assert.Equal(6, (await h.OrdersAsync()).Count);
        var holding = Assert.Single((await h.PortfolioAsync(Jonas))!.Holdings);
        Assert.Equal((0.00009m, 3.60m), (holding.Units, holding.CostBasisEur));
        Assert.All(await h.ReceiptsAsync(), r => Assert.Equal(RoundUpStatus.Completed, r.Status));
    }

    [Fact]
    public async Task OnePriceMissing_ChargesNothingAndBuysNothing()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas, 1, new AssetAllocation("BTC", 50m), new AssetAllocation("SPY", 50m));
        h.Prices.Prices.TryRemove("SPY", out _);
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        Assert.Equal(0, h.Accounts.DebitCalls);
        Assert.Empty(await h.OrdersAsync());
        var receipt = (await h.ReceiptAsync(payment.TransactionId))!;
        Assert.Equal((RoundUpStatus.Failed, RoundUpInvestor.PriceUnavailable), (receipt.Status, receipt.ReasonCode));
        Assert.Equal("ROUND_UP_FAILED", Assert.Single(h.Audit.Entries).Action);
    }

    [Theory]
    [InlineData(AccountOperationException.InsufficientFunds)]
    [InlineData(AccountOperationException.KycNotVerified)]
    [InlineData(AccountOperationException.AccountNotActive)]
    public async Task AccountRefusesTheDebit_IsSkippedAndBuysNothing(string code)
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        h.Accounts.FailNext(new AccountOperationException(code, "refused"));
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        Assert.Empty(h.Accounts.Debits);
        Assert.Empty(await h.OrdersAsync());
        var receipt = (await h.ReceiptAsync(payment.TransactionId))!;
        Assert.Equal((RoundUpStatus.Skipped, code), (receipt.Status, receipt.ReasonCode));
        Assert.Equal("ROUND_UP_SKIPPED", Assert.Single(h.Audit.Entries).Action);
    }

    [Fact]
    public async Task ConcurrentUpdate_IsRetriedThenInvested()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        var conflict = new AccountOperationException(AccountOperationException.ConcurrentUpdate, "try again");
        h.Accounts.FailNext(conflict, conflict);
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        Assert.Equal(3, h.Accounts.DebitCalls);
        Assert.Single(h.Accounts.Debits);
        Assert.Equal(RoundUpStatus.Completed, (await h.ReceiptAsync(payment.TransactionId))!.Status);
    }

    [Fact]
    public async Task ConcurrentUpdateEveryTime_GivesUpWithoutCharging()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        h.Accounts.AlwaysFail = new AccountOperationException(AccountOperationException.ConcurrentUpdate, "try again");
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        Assert.Equal(RoundUpInvestor.MaxAttempts, h.Accounts.DebitCalls);
        var receipt = (await h.ReceiptAsync(payment.TransactionId))!;
        Assert.Equal((RoundUpStatus.Skipped, AccountOperationException.ConcurrentUpdate), (receipt.Status, receipt.ReasonCode));
    }

    [Fact]
    public async Task UnexpectedDebitError_FailsWithoutBuying()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        h.Accounts.FailNext(new TimeoutException("database timeout"));
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        Assert.Empty(await h.OrdersAsync());
        var receipt = (await h.ReceiptAsync(payment.TransactionId))!;
        Assert.Equal((RoundUpStatus.Failed, RoundUpInvestor.DebitFailed), (receipt.Status, receipt.ReasonCode));
    }

    [Fact]
    public async Task NoActiveIndividualEuroAccount_IsSkipped()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas, currency: "USD");
        h.Accounts.AddAccount(Jonas, type: "Group");
        h.Accounts.AddAccount(Jonas, status: "Blocked");
        h.Accounts.AddAccount(Guid.NewGuid());
        await h.EnableAsync(Jonas);
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        Assert.Equal(0, h.Accounts.DebitCalls);
        var receipt = (await h.ReceiptAsync(payment.TransactionId))!;
        Assert.Equal((RoundUpStatus.Skipped, RoundUpInvestor.NoEurAccount), (receipt.Status, receipt.ReasonCode));
    }

    [Fact]
    public async Task CardOnASecondAccount_ChargesTheCardsAccount()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas, balance: 0m);
        var cardAccount = h.Accounts.AddAccount(Jonas, balance: 500m);
        await h.EnableAsync(Jonas);
        var payment = RoundUpHarness.Payment(Jonas, accountId: cardAccount.Id);

        await h.InvestAsync(payment);

        Assert.Equal(cardAccount.Id, Assert.Single(h.Accounts.Debits).AccountId);
        Assert.Equal((RoundUpStatus.Completed, (Guid?)cardAccount.Id), ((await h.ReceiptAsync(payment.TransactionId))!.Status, (await h.ReceiptAsync(payment.TransactionId))!.AccountId));
    }

    [Theory]
    [InlineData("USD", "Individual", "Active")]
    [InlineData("EUR", "Shared", "Active")]
    [InlineData("EUR", "Individual", "Blocked")]
    public async Task CardsAccountCantTakeTheRoundUp_ChargesTheFirstEuroAccount(string currency, string type, string status)
    {
        await using var h = await HarnessAsync();
        var primary = h.Accounts.AddAccount(Jonas);
        var cardAccount = h.Accounts.AddAccount(Jonas, currency: currency, type: type, status: status);
        await h.EnableAsync(Jonas);

        await h.InvestAsync(RoundUpHarness.Payment(Jonas, accountId: cardAccount.Id));

        Assert.Equal(primary.Id, Assert.Single(h.Accounts.Debits).AccountId);
    }

    [Fact]
    public async Task CardsAccountIsSomeoneElses_ChargesOnlyTheUsersOwnAccount()
    {
        await using var h = await HarnessAsync();
        var primary = h.Accounts.AddAccount(Jonas);
        var other = h.Accounts.AddAccount(Guid.NewGuid());
        await h.EnableAsync(Jonas);

        await h.InvestAsync(RoundUpHarness.Payment(Jonas, accountId: other.Id));

        Assert.Equal(primary.Id, Assert.Single(h.Accounts.Debits).AccountId);
    }

    [Fact]
    public async Task SeveralAccounts_ChargesTheFirstActiveIndividualEuroAccount()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas, currency: "USD");
        h.Accounts.AddAccount(Jonas, status: "Closed");
        var primary = h.Accounts.AddAccount(Jonas);
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);

        await h.InvestAsync(RoundUpHarness.Payment(Jonas));

        Assert.Equal(primary.Id, Assert.Single(h.Accounts.Debits).AccountId);
    }

    [Fact]
    public async Task AuditLogDown_StillInvests()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        h.Audit.Fail = true;
        var payment = RoundUpHarness.Payment(Jonas);

        await h.InvestAsync(payment);

        Assert.Equal(RoundUpStatus.Completed, (await h.ReceiptAsync(payment.TransactionId))!.Status);
        Assert.Single(await h.OrdersAsync());
    }

    [Fact]
    public async Task OrdersCannotBeSaved_KeepsTheReceiptChargedForLater()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        var payment = RoundUpHarness.Payment(Jonas);
        // An order for this payment already exists (e.g. saved by hand), so saving the round-up's order fails every time.
        await h.WithDbAsync(db =>
        {
            db.Orders.Add(InvestmentOrder.CreateRoundUp(Jonas, payment.TransactionId, "BTC", 0.10m, 40000m, TestSupport.Now));
            return db.SaveChangesAsync();
        });

        await h.InvestAsync(payment);

        Assert.Single(h.Accounts.Debits);
        var receipt = (await h.ReceiptAsync(payment.TransactionId))!;
        Assert.Equal((RoundUpStatus.Charged, RoundUpInvestor.InvestingFailed), (receipt.Status, receipt.ReasonCode));
        Assert.Equal("ROUND_UP_INVESTING_FAILED", Assert.Single(h.Audit.Entries).Action);
        Assert.Null(await h.PortfolioAsync(Jonas));
    }

    [Fact]
    public async Task NullPayment_Throws()
    {
        await using var h = await HarnessAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => h.InvestAsync(null!));
    }
}
