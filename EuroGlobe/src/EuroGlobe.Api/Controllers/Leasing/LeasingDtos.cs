using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;

namespace EuroGlobe.Api.Controllers.Leasing;

public sealed class CreateLeasingRequest
{
    public Guid VehicleId { get; init; }

    public Guid AccountId { get; init; }

    public int? TermMonths { get; init; }

    public int? AnnualKm { get; init; }

    public decimal? DownPayment { get; init; }

    public BaseInsuranceType? Insurance { get; init; }

    public bool ExtendedWarranty { get; init; }

    public bool TravelCoverage { get; init; }

    internal LeasingQuoteRequest ToQuote() =>
        new(VehicleId, AccountId, TermMonths, AnnualKm, DownPayment, Insurance, ExtendedWarranty, TravelCoverage);
}

public sealed class ApproveLeasingRequest
{
    public string? TotpCode { get; init; }
}

public sealed record VehicleResponse(Guid Id, string Model, string Vin, decimal Price, int Stock, string DealerName)
{
    internal static VehicleResponse From(VehicleView v) => new(v.Id, v.Model, v.Vin, v.Price, v.Stock, v.DealerName);
}

public sealed record LeasingContractResponse(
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
    DateTimeOffset CreatedAt)
{
    internal static LeasingContractResponse From(LeasingContractView c) => new(
        c.Id, c.VehicleId, c.AccountId, c.Status, c.TermMonths, c.AnnualKm, c.VehiclePrice, c.DownPayment, c.ResidualValue,
        c.Insurance, c.ExtendedWarranty, c.TravelCoverage, c.InsuranceMonthlyPrice, c.MonthlyFee, c.PaymentsMade,
        c.NextBillingDate, c.RejectionReason, c.FailedCheck, c.CreatedAt);
}

public sealed record ApprovalResponse(
    Guid Id, LeasingState Status, decimal MonthlyFee, DateOnly? NextBillingDate, string? RejectionReason, ApprovalCheck? FailedCheck)
{
    internal static ApprovalResponse From(ApprovalResultView a) =>
        new(a.Id, a.Status, a.MonthlyFee, a.NextBillingDate, a.RejectionReason, a.FailedCheck);
}
