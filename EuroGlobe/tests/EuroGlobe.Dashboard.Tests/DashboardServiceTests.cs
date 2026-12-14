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
    private readonly FakeLeasingSummaryService _leasing = new();
    private readonly FakeVaultSummaryService _vaults = new();
    private readonly FakeExchangeRateService _rates = new();

    private DashboardService Service()
    {
        var services = new ServiceCollection()
            .AddSingleton<IAccountService>(_accounts)
            .AddSingleton<IInvestmentSummaryService>(_investments)
            .AddSingleton<ILeasingSummaryService>(_leasing)
            .AddSingleton<IVaultSummaryService>(_vaults)
            .AddSingleton<IExchangeRateService>(_rates)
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

    // The spec's SCR-05 numbers: EUR 8,420.40 + 1,230.00 + 5,200.00 = 14,850.40.
    [Fact]
    public async Task SharedVaults_CountInEveryMembersTotal()
    {
        _accounts.Accounts.Add(TestData.Account(Jonas, "EUR", 8420.40m, 8420.40m));
        var flat = Guid.NewGuid();
        _vaults.Vaults.Add(new VaultSummary(Guid.NewGuid(), "Flat Vilnius Vault", "Active", 1230m, 1100m, 1, 1, flat, "LT99402"));
        _vaults.Vaults.Add(new VaultSummary(Guid.NewGuid(), "SME Treasury", "Active", 5200m, 5200m, 0, 0, Guid.NewGuid(), "LT44901"));

        var view = await Service().GetAsync(Jonas);

        Assert.Equal([new CurrencyTotal("EUR", 14850.40m, 14720.40m)], view.Accounts!.Totals);
        Assert.Equal([null, "Flat Vilnius Vault", "SME Treasury"], view.Accounts.Accounts.Select(a => a.Name));
        Assert.Equal(new AccountView(flat, "LT99402", "EUR", "Group", 1230m, 1100m, "Active", "Flat Vilnius Vault"), view.Accounts.Accounts[1]);
    }

    [Fact]
    public async Task TheVaultCreator_HasTheVaultOnlyOnce()
    {
        var group = TestData.Account(Jonas, "EUR", 1230m, 1100m, type: "Group");
        _accounts.Accounts.Add(TestData.Account(Jonas, "EUR", 100m, 100m));
        _accounts.Accounts.Add(group);
        _vaults.Vaults.Add(new VaultSummary(Guid.NewGuid(), "Flat Vilnius Vault", "Active", 1230m, 1100m, 0, 0, group.Id, group.Iban));

        var view = await Service().GetAsync(Jonas);

        Assert.Equal([new CurrencyTotal("EUR", 1330m, 1200m)], view.Accounts!.Totals);
        Assert.Equal([null, "Flat Vilnius Vault"], view.Accounts.Accounts.Select(a => a.Name));
    }

    [Fact]
    public async Task VaultsStillFormingOrUnreadable_AreNotCounted()
    {
        _accounts.Accounts.Add(TestData.Account(Jonas));
        _vaults.Vaults.Add(new VaultSummary(Guid.NewGuid(), "Trip", "Forming", null, null, 0, 0, null, null));
        _vaults.Vaults.Add(new VaultSummary(Guid.NewGuid(), "Car fund", "Active", null, null, 0, 0, Guid.NewGuid(), "LT11111"));

        var view = await Service().GetAsync(Jonas);

        Assert.Equal([new CurrencyTotal("EUR", 100m, 100m)], view.Accounts!.Totals);
        Assert.Single(view.Accounts.Accounts);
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
    public async Task LeasesVaultsAndEurUsd_AreMapped_NotificationsAreTheVotesWaitingForMe()
    {
        var lease = Guid.NewGuid();
        _leasing.Leases.Add(new LeasingSummary(lease, "Audi Q4 e-tron", "Active", 429m, new DateOnly(2026, 12, 28)));
        var flat = Guid.NewGuid();
        _vaults.Vaults.Add(new VaultSummary(flat, "Flat Vilnius Vault", "Active", 1230m, 1100m, 3, 2, Guid.NewGuid(), "LT99402"));
        _vaults.Vaults.Add(new VaultSummary(Guid.NewGuid(), "Trip", "Forming", null, null, 0, 0, null, null));
        _vaults.Vaults.Add(new VaultSummary(Guid.NewGuid(), "SME Treasury", "Active", 5200m, 5200m, 1, 1, Guid.NewGuid(), "LT44901"));
        _rates.Rate = new ExchangeRate("EUR", "USD", 1.0842m, TestData.Now.AddMinutes(-5), true);

        var view = await Service().GetAsync(Jonas);

        Assert.Equal([new LeaseView(lease, "Audi Q4 e-tron", "Active", 429m, new DateOnly(2026, 12, 28))], view.Leasing);
        Assert.Equal(new VaultView(flat, "Flat Vilnius Vault", "Active", 1230m, 1100m, 3, 2), view.Vaults![0]);
        Assert.Equal(["Flat Vilnius Vault", "Trip", "SME Treasury"], view.Vaults.Select(v => v.Name));
        Assert.Equal(new ExchangeRateView("EUR", "USD", 1.0842m, TestData.Now.AddMinutes(-5), true), view.EurUsd);
        Assert.Equal(("EUR", "USD"), _rates.LastPair);
        Assert.Equal(3, view.Notifications);
        Assert.Empty(view.Unavailable);
    }

    [Fact]
    public async Task NoLeasesOrVaults_EmptyListsAndNoNotifications()
    {
        var view = await Service().GetAsync(Jonas);

        Assert.Equal((0, 0, 0), (view.Leasing!.Count, view.Vaults!.Count, view.Notifications));
    }

    [Fact]
    public async Task LeasingVaultsAndRateDown_TheRestStillShown()
    {
        _accounts.Accounts.Add(TestData.Account(Jonas));
        _leasing.Fail = new InvalidOperationException("Leasing database down");
        _vaults.Fail = new InvalidOperationException("Vaults database down");
        _rates.Fail = new InvalidOperationException("ECB down, no rate known");

        var view = await Service().GetAsync(Jonas);

        Assert.Equal((true, true), (view.Accounts is not null, view.Investments is not null));
        Assert.Equal([new CurrencyTotal("EUR", 100m, 100m)], view.Accounts!.Totals);
        Assert.Equal((null, null, null, 0), (view.Leasing, view.Vaults, view.EurUsd, view.Notifications));
        Assert.Equal([DashboardService.LeasingSectionName, DashboardService.VaultsSectionName, DashboardService.ExchangeRateSectionName],
            view.Unavailable);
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
            .AddSingleton<ILeasingSummaryService>(_leasing)
            .AddSingleton<IVaultSummaryService>(_vaults)
            .AddSingleton<IExchangeRateService>(_rates)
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
