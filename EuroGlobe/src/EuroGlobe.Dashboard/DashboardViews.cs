namespace EuroGlobe.Dashboard;

// SCR-05 in one response (ADR-D001). A section that could not be loaded is null and named in Unavailable,
// so one failing module never hides the rest of the dashboard.
// Notifications: vault withdrawals waiting for this user's vote, the header's "[Notification: 2]" (0 while the
// vaults section is unavailable).
public sealed record DashboardView(
    DateTimeOffset GeneratedAt,
    AccountsSection? Accounts,
    InvestmentsSection? Investments,
    IReadOnlyList<LeaseView>? Leasing,
    IReadOnlyList<VaultView>? Vaults,
    ExchangeRateView? EurUsd,
    int Notifications,
    IReadOnlyList<string> Unavailable);

// SCR-05 "CAR LEASING" (ADR-L007): active leases, the next billing date soonest first.
public sealed record LeaseView(Guid ContractId, string VehicleModel, string State, decimal MonthlyFee, DateOnly? NextBillingDate);

// SCR-05 group accounts and "[ Shared Vaults ]" (ADR-V007). Balances are null while Forming or unreadable.
public sealed record VaultView(
    Guid VaultId,
    string Name,
    string Status,
    decimal? Balance,
    decimal? AvailableBalance,
    int PendingWithdrawals,
    int AwaitingMyVote);

// The header's "[EUR/USD: 1.08]": 1 EUR = Rate USD (ADR-I012). IsStale when it is the last known rate.
public sealed record ExchangeRateView(string Base, string Quote, decimal Rate, DateTimeOffset AsOf, bool IsStale);

public sealed record AccountsSection(IReadOnlyList<CurrencyTotal> Totals, IReadOnlyList<AccountView> Accounts);

// The "composite liquid balance" per currency, over every account that isn't closed, including the group accounts
// of the user's shared vaults (ADR-A005).
public sealed record CurrencyTotal(string Currency, decimal Balance, decimal AvailableBalance);

// Name is the vault's name on a shared vault's group account, null on the user's own accounts.
public sealed record AccountView(Guid Id, string Iban, string Currency, string Type, decimal Balance, decimal AvailableBalance, string Status,
    string? Name);

// RoundUpsInvestedEur: SCR-05 "Total Saved via Round-Ups", all money card round-ups have put in (ADR-I011).
public sealed record InvestmentsSection(
    decimal ValueEur,
    decimal InvestedEur,
    decimal ProfitEur,
    decimal ProfitPercent,
    bool PricesComplete,
    bool RoundUpsEnabled,
    IReadOnlyList<AllocationView> Allocations,
    IReadOnlyList<HistoryPointView> History,
    YieldEstimate? YieldEstimate,
    decimal RoundUpsInvestedEur);

public sealed record AllocationView(string Asset, string Name, decimal? ValueEur, decimal? Percent);

public sealed record HistoryPointView(DateOnly Date, decimal ValueEur, decimal InvestedEur);

// A naive extrapolation of the market return seen so far, not a promise (ADR-D001). Null with too little history.
public sealed record YieldEstimate(decimal AnnualPercent, decimal ProjectedValueEur, int BasedOnDays, DateOnly From, DateOnly To);
