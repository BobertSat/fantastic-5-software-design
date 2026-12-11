using EuroGlobe.Investments.Domain;

namespace EuroGlobe.Investments.Application;

// What the API returns (ADR-I007). Money in EUR; a price can be stale (ADR-I003) or missing.

public sealed record AssetView(string Symbol, string Name, AssetType Type, PriceView? Price);

public sealed record PriceView(decimal PriceEur, DateTimeOffset AsOf, string Source, bool IsStale);

public sealed record AllocationView(string Asset, decimal Percent);

public sealed record RoundUpSettingsView(bool Enabled, int Multiplier, int MinMultiplier, int MaxMultiplier, IReadOnlyList<AllocationView> Allocations);

public sealed record UpdateRoundUpSettings(bool Enabled, int Multiplier, IReadOnlyList<AllocationView> Allocations);

// Value, profit and allocation are null for a holding whose price is unavailable; then PricesComplete is false.
public sealed record HoldingView(
    string Asset,
    string Name,
    decimal Units,
    decimal InvestedEur,
    decimal AverageBuyPriceEur,
    PriceView? Price,
    decimal? ValueEur,
    decimal? ProfitEur,
    decimal? ProfitPercent,
    decimal? AllocationPercent);

// RoundUpsInvestedEur: all money ever invested through card round-ups (SCR-23 "Cumulative Round-Ups"), also what
// was sold again since; InvestedEur is the cost basis of what is held now.
public sealed record PortfolioView(
    decimal InvestedEur,
    decimal ValueEur,
    decimal ProfitEur,
    decimal ProfitPercent,
    bool PricesComplete,
    IReadOnlyList<HoldingView> Holdings,
    decimal RoundUpsInvestedEur);

// AmountEur is what was paid for a buy and what was paid out for a sale.
public sealed record OrderView(
    Guid Id,
    string Asset,
    OrderSide Side,
    decimal AmountEur,
    decimal PriceEur,
    decimal Units,
    OrderSource Source,
    Guid? TransactionId,
    DateTimeOffset ExecutedAt);

// One line of the SCR-24 feed: the card payment's round-up and, once it is invested, what it bought per asset.
public sealed record RoundUpView(
    Guid TransactionId,
    decimal RoundedAmountEur,
    decimal AmountEur,
    RoundUpStatus Status,
    string? ReasonCode,
    DateTimeOffset CreatedAt,
    IReadOnlyList<RoundUpOrderView> Orders);

public sealed record RoundUpOrderView(string Asset, decimal Units, decimal PriceEur, decimal AmountEur);

// One day of the history chart (ADR-I009).
public sealed record PerformancePointView(DateOnly Date, decimal ValueEur, decimal InvestedEur, decimal ProfitEur, decimal YieldPercent);

// GainEur is what the market did over the period: the change in value minus the money put in meanwhile.
public sealed record PerformanceView(
    DateOnly From,
    DateOnly To,
    decimal StartValueEur,
    decimal EndValueEur,
    decimal NetInvestedEur,
    decimal GainEur,
    decimal GainPercent,
    IReadOnlyList<PerformancePointView> Points);
