using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Dashboard.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace EuroGlobe.Dashboard.Tests;

// SCR-05 from the modules' contracts (ADR-D001).
public sealed class DashboardServiceTests
{
    private static readonly Guid Jonas = Guid.NewGuid();

    private readonly FakeAccountService _accounts = new();
    private readonly FakeInvestmentSummaryService _investments = new();

    private DashboardService Service()
    {
        var services = new ServiceCollection()
            .AddSingleton<IAccountService>(_accounts)
            .AddSingleton<IInvestmentSummaryService>(_investments)
            .BuildServiceProvider();
        return new DashboardService(services, new FakeClock(), NullLogger<DashboardService>.Instance);
    }

    [Fact]
    public async Task Accounts_TotalsPerCurrency_WithoutClosedAccounts()
    {
        _accounts.Accounts.Add(TestData.Account(Jonas, "EUR", 100m, 90m));
        _accounts.Accounts.Add(TestData.Account(Jonas, "EUR", 50m, 50m, type: "Group"));
        _accounts.Accounts.Add(TestData.Account(Jonas, "USD", 20m, 20m));
        _accounts.Accounts.Add(TestData.Account(Jonas, "EUR", 999m, 999m, status: "Closed"));
        _accounts.Accounts.Add(TestData.Account(Guid.NewGuid(), "EUR", 1000m, 1000m)); // someone else's

        var view = await Service().GetAsync(Jonas);

        Assert.Equal([new CurrencyTotal("EUR", 150m, 140m), new CurrencyTotal("USD", 20m, 20m)], view.Accounts!.Totals);
        Assert.Equal(4, view.Accounts.Accounts.Count); // the closed one is still listed
        Assert.Equal(TestData.Now, view.GeneratedAt);
        Assert.Empty(view.Unavailable);
    }

    [Fact]
    public async Task Investments_AreMappedWithHistoryAndAYieldEstimate()
    {
        _investments.Summary = TestData.Summary(
            new InvestmentHistoryPoint(TestData.Today.AddDays(-365), 100m, 100m),
            new InvestmentHistoryPoint(TestData.Today, 110m, 100m));

        var view = await Service().GetAsync(Jonas);

        var investments = view.Investments!;
        Assert.Equal((125m, 100m, 25m, 25m, true, true), (investments.ValueEur, investments.InvestedEur, investments.ProfitEur,
            investments.ProfitPercent, investments.PricesComplete, investments.RoundUpsEnabled));
        Assert.Equal([new AllocationView("BTC", "Bitcoin", 125m, 100m)], investments.Allocations);
        Assert.Equal(80m, investments.RoundUpsInvestedEur);
        Assert.Equal(2, investments.History.Count);
        Assert.Equal((10.00m, 137.50m), (investments.YieldEstimate!.AnnualPercent, investments.YieldEstimate.ProjectedValueEur));
        Assert.Equal(DashboardService.HistoryDays, _investments.LastHistoryDays);
    }

    [Fact]
    public async Task NoHistoryYet_NoYieldEstimate()
    {
        var view = await Service().GetAsync(Jonas);

        Assert.Null(view.Investments!.YieldEstimate);
    }

    [Fact]
    public async Task InvestmentsDown_AccountsStillShown()
    {
        _accounts.Accounts.Add(TestData.Account(Jonas));
        _investments.Fail = new InvalidOperationException("Investments database down");

        var view = await Service().GetAsync(Jonas);

        Assert.Null(view.Investments);
        Assert.NotNull(view.Accounts);
        Assert.Equal([DashboardService.InvestmentsSectionName], view.Unavailable);
    }

    [Fact]
    public async Task AccountsDown_InvestmentsStillShown()
    {
        _accounts.Fail = new InvalidOperationException("Accounts down");

        var view = await Service().GetAsync(Jonas);

        Assert.Null(view.Accounts);
        Assert.NotNull(view.Investments);
        Assert.Equal([DashboardService.AccountsSectionName], view.Unavailable);
    }

    [Fact]
    public async Task AModuleThatCannotBeCreated_IsJustUnavailable()
    {
        var services = new ServiceCollection()
            .AddSingleton<IAccountService>(_accounts)
            .AddScoped<IInvestmentSummaryService>(_ => throw new InvalidOperationException("No connection string"))
            .BuildServiceProvider();
        var service = new DashboardService(services, new FakeClock(), NullLogger<DashboardService>.Instance);

        var view = await service.GetAsync(Jonas);

        Assert.Equal([DashboardService.InvestmentsSectionName], view.Unavailable);
        Assert.NotNull(view.Accounts);
    }

    [Fact]
    public async Task Cancelled_IsNotHiddenAsUnavailable()
    {
        _accounts.Fail = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Service().GetAsync(Jonas));
    }
}
