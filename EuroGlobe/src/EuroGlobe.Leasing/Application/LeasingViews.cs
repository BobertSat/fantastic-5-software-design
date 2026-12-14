using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;

namespace EuroGlobe.Leasing.Application;

public sealed record LeasingQuoteRequest(
    Guid VehicleId,
    Guid AccountId,
    int? TermMonths,
    int? AnnualKm,
    decimal? DownPayment,
    BaseInsuranceType? Insurance,
    bool ExtendedWarranty,
    bool TravelCoverage);

public sealed record VehicleView(Guid Id, string Model, string Vin, decimal Price, int Stock, string DealerName);

public sealed record LeasingContractView(
    Guid Id,
    Guid VehicleId,
    Guid AccountId,
    LeasingState Status,
    int TermMonths,
    int AnnualKm,
    decimal VehiclePrice,
    decimal DownPayment,
    decimal ResidualValue,
    BaseInsuranceType Insurance,
    bool ExtendedWarranty,
    bool TravelCoverage,
    decimal InsuranceMonthlyPrice,
    decimal MonthlyFee,
    int PaymentsMade,
    DateOnly? NextBillingDate,
    string? RejectionReason,
    ApprovalCheck? FailedCheck,
    DateTimeOffset CreatedAt);

public sealed record ApprovalResultView(
    Guid Id, LeasingState Status, decimal MonthlyFee, DateOnly? NextBillingDate, string? RejectionReason, ApprovalCheck? FailedCheck);
