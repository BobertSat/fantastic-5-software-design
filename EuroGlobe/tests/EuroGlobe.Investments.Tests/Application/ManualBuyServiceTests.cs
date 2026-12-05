using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Application;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.RoundUps;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Investments.Tests.Application;

// Acceptance criteria for buying from SCR-23 (ADR-I008), on PostgreSQL with fake Accounts, Identity and prices.
[Collection(PostgresCollection.Name)]
public sealed class ManualBuyServiceTests(PostgresFixture postgres)
{
    private static readonly Guid Jonas = Guid.NewGuid();
    private static readonly Guid Ona = Guid.NewGuid();

    private async Task<RoundUpHarness> HarnessAsync(bool verified = true)
    {
        var h = RoundUpHarness.Create(await postgres.CreateDatabaseAsync());
        h.Kyc.Verified[Jonas] = verified;
        return h;
    }

    private static async Task<OrderView> BuyAsync(RoundUpHarness h, BuyRequest request, Guid? userId = null)
    {
        await using var scope = h.Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IManualBuyService>().BuyAsync(userId ?? Jonas, request);
    }

    private static BuyRequest Buy(string asset = "BTC", decimal amountEur = 100m, string? code = "123456", Guid? accountId = null) =>
        new(asset, amountEur, code, accountId);

    [Fact]
    public async Task Buy100EurOfBitcoin_ChargesOnceAndAddsTheHolding()
    {
        await using var h = await HarnessAsync();
        var account = h.Accounts.AddAccount(Jonas, balance: 500m);

        var order = await BuyAsync(h, Buy());

        Assert.Equal(("BTC", 100m, 40000m, 0.0025m, OrderSource.Manual, (Guid?)null), (order.Asset, order.AmountEur, order.PriceEur, order.Units, order.Source, order.TransactionId));
        var debit = Assert.Single(h.Accounts.Debits);
        Assert.Equal((account.Id, (Guid?)order.Id), (debit.AccountId, debit.Reference));
        Assert.Equal(new LedgerLine(100m, LedgerEntryType.Withdrawal, "Investment: BTC"), Assert.Single(debit.Lines));
        var saved = Assert.Single(await h.OrdersAsync());
        Assert.Equal((order.Id, OrderSource.Manual), (saved.Id, saved.Source));
        var holding = Assert.Single((await h.PortfolioAsync(Jonas))!.Holdings);
        Assert.Equal((0.0025m, 100m), (holding.Units, holding.CostBasisEur));
        var audit = Assert.Single(h.Audit.Entries);
        Assert.Equal((Jonas, "INVESTMENT_BOUGHT", "InvestmentOrder", order.Id.ToString(), "100.00 EUR: BTC 0.0025 at 40000.00"),
            (audit.UserId!.Value, audit.Action, audit.EntityType, audit.EntityId, audit.Details));
        Assert.Empty(h.Accounts.Credits);
    }

    [Fact]
    public async Task BuyAfterARoundUp_AddsToTheSameHolding()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        await h.InvestAsync(RoundUpHarness.Payment(Jonas)); // 0.60 EUR of BTC

        await BuyAsync(h, Buy(amountEur: 20m));

        var holding = Assert.Single((await h.PortfolioAsync(Jonas))!.Holdings);
        Assert.Equal((0.000515m, 20.60m), (holding.Units, holding.CostBasisEur));
        Assert.Equal([OrderSource.RoundUp, OrderSource.Manual], (await h.OrdersAsync()).Select(o => o.Source).Order());
    }

    [Fact]
    public async Task SameCodeTwice_DoubleClickBuysOnlyOnce()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);

        await BuyAsync(h, Buy());
        var error = await Assert.ThrowsAsync<InvestmentForbiddenException>(() => BuyAsync(h, Buy()));

        Assert.Equal(InvestmentException.InvalidTotp, error.Code);
        Assert.Single(h.Accounts.Debits);
        Assert.Single(await h.OrdersAsync());
    }

    [Fact]
    public async Task WrongCode_403AndNothingCharged()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);

        var error = await Assert.ThrowsAsync<InvestmentForbiddenException>(() => BuyAsync(h, Buy(code: FakeScaService.WrongCode)));

        Assert.Equal(InvestmentException.InvalidTotp, error.Code);
        Assert.Equal(0, h.Accounts.DebitCalls);
        Assert.Empty(await h.OrdersAsync());
    }

    public static TheoryData<string, decimal, string?, string> InvalidBuys => new()
    {
        { "DOGE", 100m, "123456", "asset" },
        { " ", 100m, "123456", "asset" },
        { "BTC", 0.99m, "123456", "amountEur" },
        { "BTC", 10000.01m, "123456", "amountEur" },
        { "BTC", 1.001m, "123456", "amountEur" },
        { "BTC", 100m, null, "totpCode" },
        { "BTC", 100m, " ", "totpCode" },
    };

    [Theory]
    [MemberData(nameof(InvalidBuys))]
    public async Task Invalid_400NamesTheField_CodeNotUsedNothingCharged(string asset, decimal amount, string? code, string field)
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);

        var error = await Assert.ThrowsAsync<InvestmentValidationException>(() => BuyAsync(h, Buy(asset, amount, code)));

        Assert.Equal(field, error.Field);
        Assert.Empty(h.Sca.Calls);
        Assert.Equal(0, h.Accounts.DebitCalls);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10000)]
    public async Task AmountLimits_AreInclusive(decimal amount)
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);

        var order = await BuyAsync(h, Buy(amountEur: amount));

        Assert.Equal(amount, order.AmountEur);
    }

    [Fact]
    public async Task NotKycVerified_422_CodeNotUsed()
    {
        await using var h = await HarnessAsync(verified: false);
        h.Accounts.AddAccount(Jonas);

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => BuyAsync(h, Buy()));

        Assert.Equal(InvestmentException.KycNotVerified, error.Code);
        Assert.Empty(h.Sca.Calls);
        Assert.Equal(0, h.Accounts.DebitCalls);
    }

    [Fact]
    public async Task NoActiveEurAccount_422()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas, currency: "USD");
        h.Accounts.AddAccount(Jonas, status: "Blocked");
        h.Accounts.AddAccount(Jonas, type: "Group");

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => BuyAsync(h, Buy()));

        Assert.Equal(InvestmentException.NoEurAccount, error.Code);
        Assert.Equal(0, h.Accounts.DebitCalls);
    }

    [Fact]
    public async Task ChosenAccount_IsCharged()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        var second = h.Accounts.AddAccount(Jonas);

        await BuyAsync(h, Buy(accountId: second.Id));

        Assert.Equal(second.Id, Assert.Single(h.Accounts.Debits).AccountId);
    }

    [Fact]
    public async Task SomeoneElsesAccount_404()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        var onas = h.Accounts.AddAccount(Ona);

        var error = await Assert.ThrowsAsync<InvestmentNotFoundException>(() => BuyAsync(h, Buy(accountId: onas.Id)));

        Assert.Equal(InvestmentException.AccountNotFound, error.Code);
        Assert.Equal(0, h.Accounts.DebitCalls);
    }

    [Fact]
    public async Task ChosenUsdAccount_422()
    {
        await using var h = await HarnessAsync();
        var usd = h.Accounts.AddAccount(Jonas, currency: "USD");

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => BuyAsync(h, Buy(accountId: usd.Id)));

        Assert.Equal(InvestmentException.NoEurAccount, error.Code);
    }

    [Fact]
    public async Task StalePrice_503_CodeNotUsedNothingCharged()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        h.Prices.Stale["BTC"] = true;

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => BuyAsync(h, Buy()));

        Assert.Equal(InvestmentException.PriceUnavailable, error.Code);
        Assert.Empty(h.Sca.Calls);
        Assert.Equal(0, h.Accounts.DebitCalls);
    }

    [Fact]
    public async Task NoPrice_503()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        h.Prices.Prices.TryRemove("SPY", out _);

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => BuyAsync(h, Buy("SPY")));

        Assert.Equal(InvestmentException.PriceUnavailable, error.Code);
    }

    [Fact]
    public async Task NotEnoughMoney_422WithAccountsCode_NothingBought()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        h.Accounts.FailNext(new AccountOperationException(AccountOperationException.InsufficientFunds, "Not enough money."));

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => BuyAsync(h, Buy()));

        Assert.Equal(AccountOperationException.InsufficientFunds, error.Code);
        Assert.Empty(await h.OrdersAsync());
        Assert.Empty(h.Audit.Entries);
    }

    [Fact]
    public async Task AccountBusy_DebitIsRetried()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        var busy = new AccountOperationException(AccountOperationException.ConcurrentUpdate, "Busy.");
        h.Accounts.FailNext(busy, busy);

        await BuyAsync(h, Buy());

        Assert.Equal(3, h.Accounts.DebitCalls);
        Assert.Single(h.Accounts.Debits);
        Assert.Single(await h.OrdersAsync());
    }

    [Fact]
    public async Task AccountBusyEveryTime_422ConcurrentUpdate()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        h.Accounts.AlwaysFail = new AccountOperationException(AccountOperationException.ConcurrentUpdate, "Busy.");

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => BuyAsync(h, Buy()));

        Assert.Equal(AccountOperationException.ConcurrentUpdate, error.Code);
        Assert.Empty(await h.OrdersAsync());
    }

    [Fact]
    public async Task OrderCannotBeSaved_MoneyIsReturned()
    {
        await using var h = await HarnessAsync();
        var account = h.Accounts.AddAccount(Jonas);
        await BreakOrdersTableAsync(h);

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => BuyAsync(h, Buy()));

        Assert.Equal(InvestmentException.InvestingFailed, error.Code);
        var debit = Assert.Single(h.Accounts.Debits);
        Assert.Equal((account.Id, 100m, "Investment refund: BTC"), Assert.Single(h.Accounts.Credits));
        var audit = Assert.Single(h.Audit.Entries);
        Assert.Equal(("INVESTMENT_REFUNDED", debit.Reference.ToString()), (audit.Action, audit.EntityId));
    }

    [Fact]
    public async Task RefundFailsToo_IsAuditedForSupport()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        h.Accounts.CreditFails = new InvalidOperationException("Accounts down");
        await BreakOrdersTableAsync(h);

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => BuyAsync(h, Buy()));

        Assert.Equal(InvestmentException.InvestingFailed, error.Code);
        Assert.Equal("INVESTMENT_REFUND_FAILED", Assert.Single(h.Audit.Entries).Action);
    }

    [Fact]
    public async Task AuditLogDown_BuyStillSucceeds()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        h.Audit.Fail = true;

        await BuyAsync(h, Buy());

        Assert.Single(await h.OrdersAsync());
    }

    [Fact]
    public async Task FourBuysOfOneUserInParallel_AllSavedWithoutLosingUnits()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);

        await Task.WhenAll(Enumerable.Range(1, 4).Select(i => BuyAsync(h, Buy(amountEur: 10m, code: $"10000{i}"))));

        Assert.Equal(4, (await h.OrdersAsync()).Count);
        var holding = Assert.Single((await h.PortfolioAsync(Jonas))!.Holdings);
        Assert.Equal((0.001m, 40m), (holding.Units, holding.CostBasisEur));
    }

    [Fact]
    public async Task NullRequest_Throws()
    {
        await using var h = await HarnessAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => BuyAsync(h, null!));
    }

    private static Task BreakOrdersTableAsync(RoundUpHarness h) =>
        h.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE investments.orders RENAME TO orders_broken"));
}
