using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Domain;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.RoundUps;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Investments.Tests.Application;

// What Investments gives the Dashboard module through the contract (ADR-D001).
[Collection(PostgresCollection.Name)]
public sealed class InvestmentSummaryServiceTests(PostgresFixture postgres)
{
    private static readonly Guid Jonas = Guid.NewGuid();
    private static readonly DateOnly Today = DateOnly.FromDateTime(TestSupport.Now.UtcDateTime);

    private static async Task<InvestmentSummary> SummaryAsync(RoundUpHarness h, int days = 90)
    {
        await using var scope = h.Provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IInvestmentSummaryService>().GetSummaryAsync(Jonas, days);
    }

    [Fact]
    public async Task Summary_HasValueAllocationHistoryAndRoundUpState()
    {
        await using var h = RoundUpHarness.Create(await postgres.CreateDatabaseAsync());
        h.Accounts.AddAccount(Jonas);
        await h.EnableAsync(Jonas);
        await h.InvestAsync(RoundUpHarness.Payment(Jonas)); // 0.60 EUR of BTC at 40 000
        h.Prices.Prices["BTC"] = 50000m;
        await h.WithDbAsync(db =>
        {
            db.Snapshots.Add(new PortfolioSnapshot(Jonas, Today.AddDays(-1), 0.60m, 0.60m, 0.60m));
            db.Snapshots.Add(new PortfolioSnapshot(Jonas, Today.AddDays(-200), 1m, 1m, 1m)); // outside 90 days
            return db.SaveChangesAsync();
        });

        var summary = await SummaryAsync(h);

        Assert.Equal((0.75m, 0.60m, 0.15m, 25.00m, true, true), (summary.ValueEur, summary.InvestedEur, summary.ProfitEur,
            summary.ProfitPercent, summary.PricesComplete, summary.RoundUpsEnabled));
        Assert.Equal([new InvestmentAllocation("BTC", "Bitcoin", 0.75m, 100.00m)], summary.Allocations);
        Assert.Equal([new InvestmentHistoryPoint(Today.AddDays(-1), 0.60m, 0.60m)], summary.History);
        Assert.Equal(0.60m, summary.RoundUpsInvestedEur);
    }

    [Fact]
    public async Task NewUser_EmptySummaryWithRoundUpsOff()
    {
        await using var h = RoundUpHarness.Create(await postgres.CreateDatabaseAsync());

        var summary = await SummaryAsync(h);

        Assert.Equal((0m, false, 0m), (summary.ValueEur, summary.RoundUpsEnabled, summary.RoundUpsInvestedEur));
        Assert.Empty(summary.Allocations);
        Assert.Empty(summary.History);
    }
}
