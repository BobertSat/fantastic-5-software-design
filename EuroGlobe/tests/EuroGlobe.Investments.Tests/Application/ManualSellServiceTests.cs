using EuroGlobe.Investments.Application;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.RoundUps;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Investments.Tests.Application;

// Acceptance criteria for selling from SCR-23 (ADR-I010), on PostgreSQL with fake Accounts, Identity and prices.
// Every test starts from 0.0025 BTC bought for 100 EUR at 40,000 EUR.
[Collection(PostgresCollection.Name)]
public sealed class ManualSellServiceTests(PostgresFixture postgres)
{
    private static readonly Guid Jonas = Guid.NewGuid();

    private async Task<(RoundUpHarness H, Contracts.Interfaces.AccountSummary Account)> HarnessAsync(bool owns = true)
    {
        var h = RoundUpHarness.Create(await postgres.CreateDatabaseAsync());
        h.Kyc.Verified[Jonas] = true;
        var account = h.Accounts.AddAccount(Jonas, balance: 500m);
        if (owns)
        {
            await using var scope = h.Provider.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IManualBuyService>().BuyAsync(Jonas, new BuyRequest("BTC", 100m, "900001"));
            h.Audit.Entries.Clear();
        }

        return (h, account);
    }

    private static async Task<OrderView> SellAsync(RoundUpHarness h, SellRequest request)
    {
        await using var scope = h.Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IManualSellService>().SellAsync(Jonas, request);
    }

    private static SellRequest Sell(decimal? units = 0.001m, bool all = false, string asset = "BTC", string? code = "123456", Guid? accountId = null) =>
        new(asset, units, all, code, accountId);

    private static async Task<Holding> HoldingAsync(RoundUpHarness h) => Assert.Single((await h.PortfolioAsync(Jonas))!.Holdings);

    [Fact]
    public async Task SellPartOfTheBitcoin_PaysOutAndReducesTheHolding()
    {
        var (h, account) = await HarnessAsync();
        await using var _ = h;
        h.Prices.Prices["BTC"] = 50000m;

        var order = await SellAsync(h, Sell(0.001m));

        Assert.Equal(("BTC", OrderSide.Sell, 50m, 50000m, 0.001m, OrderSource.Manual), (order.Asset, order.Side, order.AmountEur, order.PriceEur, order.Units, order.Source));
        Assert.Equal((account.Id, 50m, "Investment sale: BTC"), Assert.Single(h.Accounts.Credits));
        var holding = await HoldingAsync(h);
        Assert.Equal((0.0015m, 60m), (holding.Units, holding.CostBasisEur));
        var saved = (await h.OrdersAsync()).Single(o => o.Side == OrderSide.Sell);
        Assert.Equal((order.Id, 50m), (saved.Id, saved.AmountEur));
        var audit = Assert.Single(h.Audit.Entries);
        Assert.Equal(("INVESTMENT_SOLD", order.Id.ToString(), "BTC 0.001 at 50000.00: 50.00 EUR paid out"), (audit.Action, audit.EntityId, audit.Details));
    }

    [Fact]
    public async Task SellAll_EmptiesTheHolding()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        var order = await SellAsync(h, Sell(units: null, all: true));

        Assert.Equal((0.0025m, 100m), (order.Units, order.AmountEur));
        var holding = await HoldingAsync(h);
        Assert.Equal((0m, 0m), (holding.Units, holding.CostBasisEur));
        await using var scope = h.Provider.CreateAsyncScope();
        Assert.Empty((await scope.ServiceProvider.GetRequiredService<IInvestmentService>().GetPortfolioAsync(Jonas)).Holdings);
    }

    [Fact]
    public async Task PayoutIsRoundedDownToWholeCents()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        var order = await SellAsync(h, Sell(0.0000003m)); // 0.012 EUR

        Assert.Equal(0.01m, order.AmountEur);
    }

    [Fact]
    public async Task OrdersList_ShowsBothSides()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;
        await SellAsync(h, Sell());

        await using var scope = h.Provider.CreateAsyncScope();
        var orders = await scope.ServiceProvider.GetRequiredService<IInvestmentService>().GetOrdersAsync(Jonas, 10);

        Assert.Equal([OrderSide.Buy, OrderSide.Sell], orders.Select(o => o.Side).Order());
    }

    [Fact]
    public async Task MoreThanOwned_422_CodeNotUsedNothingSold()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => SellAsync(h, Sell(0.003m)));

        Assert.Equal(InvestmentException.InsufficientUnits, error.Code);
        Assert.DoesNotContain(h.Sca.Calls, c => c.Code == "123456");
        Assert.Empty(h.Accounts.Credits);
        Assert.Equal(0.0025m, (await HoldingAsync(h)).Units);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NothingOwned_422(bool all)
    {
        var (h, _) = await HarnessAsync(owns: false);
        await using var __ = h;

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => SellAsync(h, Sell(all ? null : 0.001m, all)));

        Assert.Equal(InvestmentException.NothingToSell, error.Code);
        Assert.Empty(h.Sca.Calls);
    }

    [Fact]
    public async Task WorthLessThanACent_422()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => SellAsync(h, Sell(0.0000001m))); // 0.004 EUR

        Assert.Equal(InvestmentException.SaleTooSmall, error.Code);
        Assert.DoesNotContain(h.Sca.Calls, c => c.Code == "123456");
    }

    public static TheoryData<string, decimal?, string?, string> InvalidSales => new()
    {
        { "DOGE", 0.001m, "123456", "asset" },
        { "BTC", null, "123456", "units" },
        { "BTC", 0m, "123456", "units" },
        { "BTC", -0.001m, "123456", "units" },
        { "BTC", 0.00000000001m, "123456", "units" },
        { "BTC", 0.001m, null, "totpCode" },
    };

    [Theory]
    [MemberData(nameof(InvalidSales))]
    public async Task Invalid_400NamesTheField_NothingSold(string asset, decimal? units, string? code, string field)
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        var error = await Assert.ThrowsAsync<InvestmentValidationException>(() => SellAsync(h, Sell(units, asset: asset, code: code)));

        Assert.Equal(field, error.Field);
        Assert.Empty(h.Accounts.Credits);
    }

    [Fact]
    public async Task NotKycVerified_422()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;
        h.Kyc.Verified[Jonas] = false;

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => SellAsync(h, Sell()));

        Assert.Equal(InvestmentException.KycNotVerified, error.Code);
    }

    [Fact]
    public async Task NoActiveEurAccount_422()
    {
        var h = RoundUpHarness.Create(await postgres.CreateDatabaseAsync());
        await using var __ = h;
        h.Kyc.Verified[Jonas] = true;
        h.Accounts.AddAccount(Jonas, status: "Blocked");

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() => SellAsync(h, Sell()));

        Assert.Equal(InvestmentException.NoEurAccount, error.Code);
    }

    [Fact]
    public async Task ChosenAccount_GetsThePayout()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;
        var second = h.Accounts.AddAccount(Jonas);

        await SellAsync(h, Sell(accountId: second.Id));

        Assert.Equal(second.Id, Assert.Single(h.Accounts.Credits).AccountId);
    }

    [Fact]
    public async Task StalePrice_503_CodeNotUsed()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;
        h.Prices.Stale["BTC"] = true;

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => SellAsync(h, Sell()));

        Assert.Equal(InvestmentException.PriceUnavailable, error.Code);
        Assert.DoesNotContain(h.Sca.Calls, c => c.Code == "123456");
    }

    [Fact]
    public async Task WrongCode_403_NothingSold()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        var error = await Assert.ThrowsAsync<InvestmentForbiddenException>(() => SellAsync(h, Sell(code: FakeScaService.WrongCode)));

        Assert.Equal(InvestmentException.InvalidTotp, error.Code);
        Assert.Empty(h.Accounts.Credits);
        Assert.Equal(0.0025m, (await HoldingAsync(h)).Units);
    }

    [Fact]
    public async Task SameCodeTwice_SellsOnlyOnce()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        await SellAsync(h, Sell());
        await Assert.ThrowsAsync<InvestmentForbiddenException>(() => SellAsync(h, Sell()));

        Assert.Single(h.Accounts.Credits);
    }

    [Fact]
    public async Task TwoSalesOfMostOfTheHoldingAtOnce_OnlyOneGoesThrough()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;

        var results = await Task.WhenAll(
            Record(SellAsync(h, Sell(0.002m, code: "100001"))),
            Record(SellAsync(h, Sell(0.002m, code: "100002"))));

        Assert.Single(results, r => r is null);
        Assert.Equal(InvestmentException.InsufficientUnits, Assert.IsType<InvestmentRuleException>(Assert.Single(results, r => r is not null)).Code);
        Assert.Single(h.Accounts.Credits);
        Assert.Equal(0.0005m, (await HoldingAsync(h)).Units);
    }

    [Fact]
    public async Task PayoutFails_UnitsComeBack_503()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;
        h.Accounts.CreditFails = new InvalidOperationException("Accounts down");

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => SellAsync(h, Sell()));

        Assert.Equal(InvestmentException.SellingFailed, error.Code);
        var holding = await HoldingAsync(h);
        Assert.Equal((0.0025m, 100m), (holding.Units, holding.CostBasisEur));
        Assert.DoesNotContain(await h.OrdersAsync(), o => o.Side == OrderSide.Sell);
        Assert.Equal("INVESTMENT_SALE_UNDONE", Assert.Single(h.Audit.Entries).Action);
    }

    [Fact]
    public async Task PayoutAndUndoFail_IsAuditedForSupport()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;
        h.Accounts.CreditFails = new InvalidOperationException("Accounts down");
        h.Accounts.OnCredit = () => h.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE investments.orders RENAME TO orders_broken"));

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => SellAsync(h, Sell()));

        Assert.Equal(InvestmentException.SellingFailed, error.Code);
        var audit = Assert.Single(h.Audit.Entries);
        Assert.Equal("INVESTMENT_SALE_PAYOUT_FAILED", audit.Action);
    }

    [Fact]
    public async Task OrderCannotBeSaved_503_NothingPaidOut()
    {
        var (h, _) = await HarnessAsync();
        await using var __ = h;
        await h.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE investments.orders RENAME TO orders_broken"));

        var error = await Assert.ThrowsAsync<InvestmentUnavailableException>(() => SellAsync(h, Sell()));

        Assert.Equal(InvestmentException.SellingFailed, error.Code);
        Assert.Empty(h.Accounts.Credits);
        Assert.Equal(0.0025m, (await HoldingAsync(h)).Units);
    }

    [Fact]
    public async Task NullRequest_Throws()
    {
        var (h, _) = await HarnessAsync(owns: false);
        await using var __ = h;

        await Assert.ThrowsAsync<ArgumentNullException>(() => SellAsync(h, null!));
    }

    private static async Task<Exception?> Record(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
