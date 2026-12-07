using EuroGlobe.Contracts.Jobs;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Analytics;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.RoundUps;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Investments.Tests.Analytics;

// The daily history behind the performance chart (ADR-I009).
[Collection(PostgresCollection.Name)]
public sealed class PortfolioSnapshotJobTests(PostgresFixture postgres)
{
    private static readonly Guid Jonas = Guid.NewGuid();
    private static readonly Guid Ona = Guid.NewGuid();
    private static readonly DateOnly Today = DateOnly.FromDateTime(TestSupport.Now.UtcDateTime);

    private async Task<RoundUpHarness> HarnessAsync() => RoundUpHarness.Create(await postgres.CreateDatabaseAsync());

    private static async Task<JobContext> RunAsync(RoundUpHarness h)
    {
        var clock = h.Provider.GetRequiredService<IClock>();
        var context = new JobContext(Guid.NewGuid(), "investment-snapshots", clock.UtcNow, JobTrigger.Scheduled, clock);
        await using var scope = h.Provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PortfolioSnapshotJob>().ExecuteAsync(context, CancellationToken.None);
        return context;
    }

    private static Task<List<PortfolioSnapshot>> SnapshotsAsync(RoundUpHarness h) =>
        h.WithDbAsync(db => db.Snapshots.AsNoTracking().OrderBy(s => s.ValueEur).ToListAsync());

    // A portfolio as if the user had bought these (asset, EUR, price) earlier.
    private static Task SeedAsync(RoundUpHarness h, Guid userId, params (string Asset, decimal AmountEur, decimal PriceEur)[] buys) =>
        h.WithDbAsync(db =>
        {
            var portfolio = new InvestmentPortfolio(userId);
            foreach (var (asset, amount, price) in buys)
            {
                var order = InvestmentOrder.CreateManual(userId, asset, amount, price, TestSupport.Now.AddDays(-10));
                db.Orders.Add(order);
                portfolio.ApplyOrder(order);
            }

            db.Portfolios.Add(portfolio);
            return db.SaveChangesAsync();
        });

    [Fact]
    public void RunsDailyAfterTheTradingDay()
    {
        var job = new PortfolioSnapshotJob(null!, null!, null!);

        Assert.Equal(("investment-snapshots", JobScheduleKind.Daily, new TimeOnly(22, 0)), (job.Name, job.Schedule.Kind, job.Schedule.TimeOfDayUtc));
    }

    [Fact]
    public async Task StoresTodaysValueAndInvestedPerUser()
    {
        await using var h = await HarnessAsync();
        await SeedAsync(h, Jonas, ("BTC", 100m, 40000m)); // 0.0025 BTC
        await SeedAsync(h, Ona, ("BTC", 40m, 40000m), ("SPY", 50m, 500m)); // 0.001 BTC + 0.1 SPY
        h.Prices.Prices["BTC"] = 50000m;
        h.Prices.Prices["SPY"] = 600m;

        var context = await RunAsync(h);

        var snapshots = await SnapshotsAsync(h);
        Assert.Equal([(Ona, 110.00m, 90m, Today), (Jonas, 125.00m, 100m, Today)],
            snapshots.Select(s => (s.UserId, s.ValueEur, s.InvestedEur, s.Date)));
        Assert.Equal((2, 0), (context.ItemsProcessed, context.ItemsFailed));
        Assert.Equal(1, h.Prices.Calls.Count(c => c == "BTC")); // one price call per asset per run
    }

    [Fact]
    public async Task AfterASale_NetInvestedIsBuysMinusPayouts()
    {
        await using var h = await HarnessAsync();
        await SeedAsync(h, Jonas, ("BTC", 100m, 40000m)); // 0.0025 BTC
        await SeedAsync(h, Ona, ("SPY", 50m, 500m));
        await h.WithDbAsync(async db =>
        {
            // Sold 0.001 BTC at 50,000: 50 EUR paid out, 40 EUR of cost basis gone.
            var portfolio = await db.Portfolios.Include(p => p.Holdings).SingleAsync(p => p.UserId == Jonas);
            portfolio.Sell("BTC", 0.001m);
            db.Orders.Add(InvestmentOrder.CreateSale(Jonas, "BTC", 0.001m, 50000m, TestSupport.Now.AddDays(-1)));
            await db.SaveChangesAsync();
        });
        h.Prices.Prices["BTC"] = 50000m;

        await RunAsync(h);

        var jonas = (await SnapshotsAsync(h)).Single(s => s.UserId == Jonas);
        Assert.Equal((75m, 60m, 50m), (jonas.ValueEur, jonas.InvestedEur, jonas.NetInvestedEur));
        Assert.Equal(50m, (await SnapshotsAsync(h)).Single(s => s.UserId == Ona).NetInvestedEur);
    }

    [Fact]
    public async Task RunTwiceTheSameDay_AddsNothingNew()
    {
        await using var h = await HarnessAsync();
        await SeedAsync(h, Jonas, ("BTC", 100m, 40000m));
        await RunAsync(h);

        var second = await RunAsync(h);

        Assert.Single(await SnapshotsAsync(h));
        Assert.Equal((0, 0), (second.ItemsProcessed, second.ItemsFailed));
    }

    [Fact]
    public async Task NextDay_AddsANewPoint()
    {
        await using var h = await HarnessAsync();
        await SeedAsync(h, Jonas, ("BTC", 100m, 40000m));
        await RunAsync(h);
        ((TestDoubles.FakeClock)h.Provider.GetRequiredService<IClock>()).UtcNow = TestSupport.Now.AddDays(1);

        await RunAsync(h);

        Assert.Equal([Today, Today.AddDays(1)], (await SnapshotsAsync(h)).Select(s => s.Date).Order());
    }

    [Fact]
    public async Task APriceIsMissing_ThatUserIsSkippedOthersAreSaved()
    {
        await using var h = await HarnessAsync();
        await SeedAsync(h, Jonas, ("BTC", 100m, 40000m));
        await SeedAsync(h, Ona, ("BTC", 40m, 40000m), ("SPY", 50m, 500m));
        h.Prices.Prices.TryRemove("SPY", out _);

        var context = await RunAsync(h);

        Assert.Equal(Jonas, Assert.Single(await SnapshotsAsync(h)).UserId);
        Assert.Equal((1, 1), (context.ItemsProcessed, context.ItemsFailed));
    }

    [Fact]
    public async Task StalePrice_IsUsed()
    {
        await using var h = await HarnessAsync();
        await SeedAsync(h, Jonas, ("BTC", 100m, 40000m));
        h.Prices.Stale["BTC"] = true;

        await RunAsync(h);

        Assert.Equal(100m, Assert.Single(await SnapshotsAsync(h)).ValueEur);
    }

    [Fact]
    public async Task EmptyPortfolio_IsSkippedWithoutFailing()
    {
        await using var h = await HarnessAsync();
        await SeedAsync(h, Jonas);

        var context = await RunAsync(h);

        Assert.Empty(await SnapshotsAsync(h));
        Assert.Equal((0, 0), (context.ItemsProcessed, context.ItemsFailed));
    }

    [Fact]
    public async Task MoreUsersThanOneBatch_AllGetASnapshot()
    {
        await using var h = await HarnessAsync();
        var users = Enumerable.Range(0, PortfolioSnapshotJob.BatchSize + 5).Select(_ => Guid.NewGuid()).ToList();
        foreach (var user in users)
        {
            await SeedAsync(h, user, ("BTC", 10m, 40000m));
        }

        var context = await RunAsync(h);

        Assert.Equal(users.Count, context.ItemsProcessed);
        Assert.Equal(users.Count, (await SnapshotsAsync(h)).Count);
    }

    [Fact]
    public async Task Cancelled_Throws()
    {
        await using var h = await HarnessAsync();
        var clock = h.Provider.GetRequiredService<IClock>();
        var context = new JobContext(Guid.NewGuid(), "investment-snapshots", clock.UtcNow, JobTrigger.Manual, clock);
        await using var scope = h.Provider.CreateAsyncScope();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scope.ServiceProvider.GetRequiredService<PortfolioSnapshotJob>().ExecuteAsync(context, new CancellationToken(true)));
    }
}
