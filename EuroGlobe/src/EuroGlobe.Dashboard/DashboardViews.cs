namespace EuroGlobe.Dashboard;

// SCR-05 in one response (ADR-D001). A section that could not be loaded is null and named in Unavailable,
// so one failing module never hides the rest of the dashboard.
public sealed record DashboardView(
    DateTimeOffset GeneratedAt,
    AccountsSection? Accounts,
    InvestmentsSection? Investments,
    IReadOnlyList<string> Unavailable);

public sealed record AccountsSection(IReadOnlyList<CurrencyTotal> Totals, IReadOnlyList<AccountView> Accounts);

// The "composite liquid balance" per currency, over every account that isn't closed (ADR-A005).
public sealed record CurrencyTotal(string Currency, decimal Balance, decimal AvailableBalance);

public sealed record AccountView(Guid Id, string Iban, string Currency, string Type, decimal Balance, decimal AvailableBalance, string Status);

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
