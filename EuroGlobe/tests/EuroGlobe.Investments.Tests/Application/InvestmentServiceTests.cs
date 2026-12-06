using EuroGlobe.Investments.Application;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.RoundUps;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Investments.Tests.Application;

// SCR-23/24 read endpoints and round-up settings (ADR-I007), on PostgreSQL.
[Collection(PostgresCollection.Name)]
public sealed class InvestmentServiceTests(PostgresFixture postgres)
{
    private static readonly Guid Jonas = Guid.NewGuid();
    private static readonly Guid Ona = Guid.NewGuid();
    private static readonly DateOnly Today = DateOnly.FromDateTime(TestSupport.Now.UtcDateTime);

    private static readonly AllocationView[] AllBitcoin = [new("BTC", 100m)];

    private async Task<RoundUpHarness> HarnessAsync() => RoundUpHarness.Create(await postgres.CreateDatabaseAsync());

    private static async Task<T> ServiceAsync<T>(RoundUpHarness h, Func<IInvestmentService, Task<T>> action)
    {
        await using var scope = h.Provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IInvestmentService>());
    }

    [Fact]
    public async Task Assets_ListsTheCatalogWithPrices_AndNullWhenAPriceIsUnavailable()
    {
        await using var h = await HarnessAsync();
        h.Prices.Prices.TryRemove("SPY", out _);

        var assets = await ServiceAsync(h, s => s.GetAssetsAsync());

        var btc = Assert.Single(assets, a => a.Symbol == "BTC");
        Assert.Equal((AssetType.Crypto, 40000m, "Fake", false), (btc.Type, btc.Price!.PriceEur, btc.Price.Source, btc.Price.IsStale));
        Assert.Null(Assert.Single(assets, a => a.Symbol == "SPY").Price);
    }

    [Fact]
    public async Task Settings_NeverSaved_AreOffWithTheDefaultBitcoinAllocation()
    {
        await using var h = await HarnessAsync();

        var settings = await ServiceAsync(h, s => s.GetRoundUpSettingsAsync(Jonas));

        Assert.Equal((false, 1, 1, 10), (settings.Enabled, settings.Multiplier, settings.MinMultiplier, settings.MaxMultiplier));
        Assert.Equal(AllBitcoin, settings.Allocations);
        Assert.Equal(0, await h.WithDbAsync(db => db.RoundUpSettings.CountAsync()));
    }

    [Fact]
    public async Task UpdateSettings_VerifiedUser_SavesAndChangesTheSameRow()
    {
        await using var h = await HarnessAsync();
        h.Kyc.Verified[Jonas] = true;

        await ServiceAsync(h, s => s.UpdateRoundUpSettingsAsync(Jonas, new UpdateRoundUpSettings(true, 3, [new("BTC", 70m), new("SPY", 30m)])));
        var saved = await ServiceAsync(h, s => s.UpdateRoundUpSettingsAsync(Jonas, new UpdateRoundUpSettings(true, 2, [new("SPY", 100m)])));

        Assert.Equal((true, 2), (saved.Enabled, saved.Multiplier));
        var read = await ServiceAsync(h, s => s.GetRoundUpSettingsAsync(Jonas));
        Assert.Equal((true, 2), (read.Enabled, read.Multiplier));
        Assert.Equal([new AllocationView("SPY", 100m)], read.Allocations);
        Assert.Equal(1, await h.WithDbAsync(db => db.RoundUpSettings.CountAsync()));
    }

    [Fact]
    public async Task UpdateSettings_TurningOnWithoutKyc_IsRefusedAndNothingIsSaved()
    {
        await using var h = await HarnessAsync();

        var error = await Assert.ThrowsAsync<InvestmentRuleException>(() =>
            ServiceAsync(h, s => s.UpdateRoundUpSettingsAsync(Jonas, new UpdateRoundUpSettings(true, 1, AllBitcoin))));

        Assert.Equal(InvestmentException.KycNotVerified, error.Code);
        Assert.Equal(0, await h.WithDbAsync(db => db.RoundUpSettings.CountAsync()));
    }

    [Fact]
    public async Task UpdateSettings_TurningOffWithoutKyc_IsAllowed()
    {
        await using var h = await HarnessAsync();

        var saved = await ServiceAsync(h, s => s.UpdateRoundUpSettingsAsync(Jonas, new UpdateRoundUpSettings(false, 1, AllBitcoin)));

        Assert.False(saved.Enabled);
        Assert.False((await h.WithDbAsync(db => db.RoundUpSettings.SingleAsync())).Enabled);
    }

    [Fact]
    public async Task UpdateSettings_TwoFirstSavesAtOnce_BothSucceedWithOneRow()
    {
        await using var h = await HarnessAsync();
        h.Kyc.Verified[Jonas] = true;

        await Task.WhenAll(Enumerable.Range(1, 4).Select(m =>
            ServiceAsync(h, s => s.UpdateRoundUpSettingsAsync(Jonas, new UpdateRoundUpSettings(true, m, AllBitcoin)))));

        Assert.Equal(1, await h.WithDbAsync(db => db.RoundUpSettings.CountAsync()));
    }

    public static TheoryData<int, AllocationView[]?, string> InvalidSettings => new()
    {
        { 0, AllBitcoin, "multiplier" },
        { 11, AllBitcoin, "multiplier" },
        { 1, null, "allocations" },
        { 1, [], "allocations" },
        { 1, Enumerable.Range(0, 11).Select(_ => new AllocationView("BTC", 1m)).ToArray(), "allocations" },
        { 1, [new("DOGE", 100m)], "allocations[0].asset" },
        { 1, [new("BTC", 50m), new(" ", 50m)], "allocations[1].asset" },
        { 1, [new("BTC", 0m)], "allocations[0].percent" },
        { 1, [new("BTC", 100.01m)], "allocations[0].percent" },
        { 1, [new("BTC", 33.333m), new("SPY", 66.667m)], "allocations[0].percent" },
        { 1, [new("BTC", 50m), new("BTC", 50m)], "allocations" },
        { 1, [new("BTC", 60m), new("SPY", 30m)], "allocations" },
    };

    [Theory]
    [MemberData(nameof(InvalidSettings))]
    public async Task UpdateSettings_Invalid_NamesTheWrongField(int multiplier, AllocationView[]? allocations, string field)
    {
        await using var h = await HarnessAsync();
        h.Kyc.Verified[Jonas] = true;

        var error = await Assert.ThrowsAsync<InvestmentValidationException>(() =>
            ServiceAsync(h, s => s.UpdateRoundUpSettingsAsync(Jonas, new UpdateRoundUpSettings(true, multiplier, allocations!))));

        Assert.Equal((InvestmentException.ValidationFailed, field), (error.Code, error.Field));
    }

    [Fact]
    public async Task Portfolio_NothingInvested_IsEmptyAndComplete()
    {
        await using var h = await HarnessAsync();

        var portfolio = await ServiceAsync(h, s => s.GetPortfolioAsync(Jonas));

        Assert.Equal(new PortfolioView(0m, 0m, 0m, 0m, true, []), portfolio with { Holdings = [] });
        Assert.Empty(portfolio.Holdings);
    }

    [Fact]
    public async Task Portfolio_BitcoinRose_ShowsValueAndProfit()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        await h.InvestAsync(RoundUpHarness.Payment(Jonas)); // 0.60 EUR at 40 000 = 0.000015 BTC
        h.Prices.Prices["BTC"] = 50000m;

        var portfolio = await ServiceAsync(h, s => s.GetPortfolioAsync(Jonas));

        Assert.Equal((0.60m, 0.75m, 0.15m, 25.00m, true), (portfolio.InvestedEur, portfolio.ValueEur, portfolio.ProfitEur, portfolio.ProfitPercent, portfolio.PricesComplete));
        var btc = Assert.Single(portfolio.Holdings);
        Assert.Equal(("BTC", "Bitcoin", 0.000015m, 0.60m, 40000m, 0.75m, 0.15m, 25.00m, 100.00m),
            (btc.Asset, btc.Name, btc.Units, btc.InvestedEur, btc.AverageBuyPriceEur, btc.ValueEur, btc.ProfitEur, btc.ProfitPercent, btc.AllocationPercent));
        Assert.Equal(50000m, btc.Price!.PriceEur);
    }

    [Fact]
    public async Task Portfolio_APriceIsMissing_ThatHoldingHasNoValueAndProfitCountsOnlyPricedOnes()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas, 1, new AssetAllocation("BTC", 50m), new AssetAllocation("SPY", 50m));
        await h.InvestAsync(RoundUpHarness.Payment(Jonas));
        h.Prices.Prices.TryRemove("SPY", out _);

        var portfolio = await ServiceAsync(h, s => s.GetPortfolioAsync(Jonas));

        Assert.Equal((0.60m, 0.30m, 0m, 0m, false), (portfolio.InvestedEur, portfolio.ValueEur, portfolio.ProfitEur, portfolio.ProfitPercent, portfolio.PricesComplete));
        Assert.Equal(["BTC", "SPY"], portfolio.Holdings.Select(x => x.Asset));
        var spy = portfolio.Holdings[1];
        Assert.Equal((0.30m, (PriceView?)null, (decimal?)null, (decimal?)null, (decimal?)null, (decimal?)null),
            (spy.InvestedEur, spy.Price, spy.ValueEur, spy.ProfitEur, spy.ProfitPercent, spy.AllocationPercent));
        Assert.Equal(100.00m, portfolio.Holdings[0].AllocationPercent);
    }

    [Fact]
    public async Task OrdersAndRoundUps_OnlyTheUsersOwn_LimitedByTake()
    {
        await using var h = await HarnessAsync();
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        var first = RoundUpHarness.Payment(Jonas);
        await h.InvestAsync(first);
        await h.InvestAsync(RoundUpHarness.Payment(Jonas, 3.10m, 0.90m));

        var orders = await ServiceAsync(h, s => s.GetOrdersAsync(Jonas, 50));
        var roundUps = await ServiceAsync(h, s => s.GetRoundUpsAsync(Jonas, 50));

        Assert.Equal([0.60m, 0.90m], orders.Select(o => o.AmountEur).Order());
        Assert.All(orders, o => Assert.Equal(("BTC", OrderSource.RoundUp), (o.Asset, o.Source)));
        Assert.Contains(orders, o => o.TransactionId == first.TransactionId);
        Assert.Equal(2, roundUps.Count);
        Assert.All(roundUps, r => Assert.Equal(RoundUpStatus.Completed, r.Status));
        Assert.Single(await ServiceAsync(h, s => s.GetOrdersAsync(Jonas, 1)));
        Assert.Single(await ServiceAsync(h, s => s.GetRoundUpsAsync(Jonas, 1)));
        Assert.Empty(await ServiceAsync(h, s => s.GetOrdersAsync(Ona, 50)));
        Assert.Empty(await ServiceAsync(h, s => s.GetRoundUpsAsync(Ona, 50)));
    }

    // Without sales, the net invested equals the cost basis.
    private static Task SnapshotAsync(RoundUpHarness h, Guid userId, int daysAgo, decimal value, decimal invested, decimal? netInvested = null) =>
        h.WithDbAsync(db =>
        {
            db.Snapshots.Add(new PortfolioSnapshot(userId, Today.AddDays(-daysAgo), value, invested, netInvested ?? invested));
            return db.SaveChangesAsync();
        });

    [Fact]
    public async Task Performance_ProfitTakenByASaleCountsAsGain()
    {
        await using var h = await HarnessAsync();
        await SnapshotAsync(h, Jonas, 2, 100m, 100m); // bought for 100
        // Grew to 120, half sold for 60: 60 left (cost 50), 100 - 60 = 40 net still put in.
        await SnapshotAsync(h, Jonas, 0, 60m, 50m, netInvested: 40m);

        var performance = await ServiceAsync(h, s => s.GetPerformanceAsync(Jonas, 30));

        Assert.Equal((-60m, 20m, 20m), (performance.NetInvestedEur, performance.GainEur, performance.GainPercent));
    }

    [Fact]
    public async Task Performance_NoHistory_IsEmpty()
    {
        await using var h = await HarnessAsync();

        var performance = await ServiceAsync(h, s => s.GetPerformanceAsync(Jonas, 30));

        Assert.Equal((Today.AddDays(-29), Today, 0m, 0m), (performance.From, performance.To, performance.GainEur, performance.EndValueEur));
        Assert.Empty(performance.Points);
    }

    [Fact]
    public async Task Performance_GainIsTheMarketMoveWithoutNewMoney()
    {
        await using var h = await HarnessAsync();
        await SnapshotAsync(h, Jonas, 30, 1m, 1m); // outside a 30-day window
        await SnapshotAsync(h, Jonas, 2, 100m, 100m);
        await SnapshotAsync(h, Jonas, 1, 110m, 100m);
        await SnapshotAsync(h, Jonas, 0, 160m, 150m); // €50 more invested, worth €10 more than put in
        await SnapshotAsync(h, Ona, 0, 999m, 1m);

        var performance = await ServiceAsync(h, s => s.GetPerformanceAsync(Jonas, 30));

        Assert.Equal((100m, 160m, 50m, 10m, 6.67m),
            (performance.StartValueEur, performance.EndValueEur, performance.NetInvestedEur, performance.GainEur, performance.GainPercent));
        Assert.Equal([(Today.AddDays(-2), 0m, 0m), (Today.AddDays(-1), 10m, 10.00m), (Today, 10m, 6.67m)],
            performance.Points.Select(p => (p.Date, p.ProfitEur, p.YieldPercent)));
    }

    [Fact]
    public async Task Performance_ShorterWindow_StartsLater()
    {
        await using var h = await HarnessAsync();
        await SnapshotAsync(h, Jonas, 2, 100m, 100m);
        await SnapshotAsync(h, Jonas, 1, 110m, 100m);
        await SnapshotAsync(h, Jonas, 0, 160m, 150m);

        var performance = await ServiceAsync(h, s => s.GetPerformanceAsync(Jonas, 2));

        Assert.Equal((2, 110m, 0m, 0m), (performance.Points.Count, performance.StartValueEur, performance.GainEur, performance.GainPercent));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(366)]
    public async Task Performance_DaysOutOfRange_IsAValidationError(int days)
    {
        await using var h = await HarnessAsync();

        var error = await Assert.ThrowsAsync<InvestmentValidationException>(() => ServiceAsync(h, s => s.GetPerformanceAsync(Jonas, days)));

        Assert.Equal("days", error.Field);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public async Task OrdersAndRoundUps_TakeOutOfRange_IsAValidationError(int take)
    {
        await using var h = await HarnessAsync();

        var orders = await Assert.ThrowsAsync<InvestmentValidationException>(() => ServiceAsync(h, s => s.GetOrdersAsync(Jonas, take)));
        var roundUps = await Assert.ThrowsAsync<InvestmentValidationException>(() => ServiceAsync(h, s => s.GetRoundUpsAsync(Jonas, take)));

        Assert.Equal(("take", "take"), (orders.Field, roundUps.Field));
    }
}
