using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Dashboard;

public interface IDashboardService
{
    Task<DashboardView> GetAsync(Guid userId, CancellationToken cancellationToken = default);
}

// Reads each module through its contract. A failing module is logged and left out (spec §3.3: an investments
// failure must not affect the rest of the bank), so the customer still sees their money.
// Each contract is resolved inside its own section: a module that can't even be created (e.g. no database) is just
// another failure of that section, not a 500 for the whole dashboard.
internal sealed class DashboardService(
    IServiceProvider services,
    IClock clock,
    ILogger<DashboardService> logger) : IDashboardService
{
    public const string AccountsSectionName = "accounts";
    public const string InvestmentsSectionName = "investments";
    public const string LeasingSectionName = "leasing";
    public const string VaultsSectionName = "vaults";
    public const string ExchangeRateSectionName = "exchange rate";
    // Enough for the chart and for a yield estimate (YieldEstimator.MinDays).
    public const int HistoryDays = 90;

    public async Task<DashboardView> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var unavailable = new List<string>();

        var accounts = await LoadAsync(AccountsSectionName, unavailable, () =>
            services.GetRequiredService<IAccountService>().GetAccountsAsync(userId, cancellationToken));

        var investmentsSection = await LoadAsync(InvestmentsSectionName, unavailable, async () =>
            ToSection(await services.GetRequiredService<IInvestmentSummaryService>().GetSummaryAsync(userId, HistoryDays, cancellationToken)));

        // One after another, not in parallel: modules share scoped services (Vaults reads balances through Accounts).
        var leasingSection = await LoadAsync(LeasingSectionName, unavailable, async () =>
            (await services.GetRequiredService<ILeasingSummaryService>().GetSummariesAsync(userId, cancellationToken))
                .Select(l => new LeaseView(l.ContractId, l.VehicleModel, l.State, l.MonthlyFee, l.NextBillingDate))
                .ToList());

        var vaults = await LoadAsync(VaultsSectionName, unavailable, () =>
            services.GetRequiredService<IVaultSummaryService>().GetSummariesAsync(userId, cancellationToken));
        var vaultsSection = vaults?
            .Select(v => new VaultView(v.VaultId, v.Name, v.Status, v.Balance, v.AvailableBalance, v.PendingWithdrawals, v.AwaitingMyVote))
            .ToList();
        var accountsSection = accounts is null ? null : ToSection(accounts, vaults ?? []);

        var eurUsd = await LoadAsync(ExchangeRateSectionName, unavailable, async () =>
        {
            var rate = await services.GetRequiredService<IExchangeRateService>().GetRateAsync("EUR", "USD", cancellationToken);
            return new ExchangeRateView(rate.Base, rate.Quote, rate.Rate, rate.AsOf, rate.IsStale);
        });

        var notifications = vaultsSection?.Sum(v => v.AwaitingMyVote) ?? 0;

        return new DashboardView(clock.UtcNow, accountsSection, investmentsSection, leasingSection, vaultsSection, eurUsd, notifications,
            unavailable);
    }

    private async Task<T?> LoadAsync<T>(string section, List<string> unavailable, Func<Task<T>> load) where T : class
    {
        try
        {
            return await load();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Dashboard section {Section} could not be loaded; showing the rest.", section);
            unavailable.Add(section);
            return null;
        }
    }

    // The composite balance counts a shared vault for every member (ADR-A005). Its account belongs to the vault's
    // creator, so for them it is already in the list and only gets the vault's name.
    private static AccountsSection ToSection(IReadOnlyList<AccountSummary> own, IReadOnlyList<VaultSummary> vaults)
    {
        var views = own
            .Select(a => new AccountView(a.Id, a.Iban, a.Currency, a.Type, a.Balance, a.AvailableBalance, a.Status,
                vaults.FirstOrDefault(v => v.AccountId == a.Id)?.Name))
            .ToList();

        foreach (var vault in vaults)
        {
            if (vault is { AccountId: { } id, Iban: { } iban, Balance: { } balance, AvailableBalance: { } available }
                && own.All(a => a.Id != id))
            {
                // Vaults are EUR only (ADR-V001).
                views.Add(new AccountView(id, iban, "EUR", "Group", balance, available, "Active", vault.Name));
            }
        }

        var totals = views
            .Where(a => a.Status != "Closed")
            .GroupBy(a => a.Currency)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new CurrencyTotal(g.Key, g.Sum(a => a.Balance), g.Sum(a => a.AvailableBalance)))
            .ToList();

        return new AccountsSection(totals, views);
    }

    private static InvestmentsSection ToSection(InvestmentSummary s) => new(
        s.ValueEur,
        s.InvestedEur,
        s.ProfitEur,
        s.ProfitPercent,
        s.PricesComplete,
        s.RoundUpsEnabled,
        s.Allocations.Select(a => new AllocationView(a.Asset, a.Name, a.ValueEur, a.Percent)).ToList(),
        s.History.Select(p => new HistoryPointView(p.Date, p.ValueEur, p.InvestedEur)).ToList(),
        YieldEstimator.Estimate(s.History, s.ValueEur),
        s.RoundUpsInvestedEur);
}
