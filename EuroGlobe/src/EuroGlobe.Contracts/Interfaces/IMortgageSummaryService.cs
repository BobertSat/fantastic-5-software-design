namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// A user's open mortgages for the SCR-05 "Active products at a glance" card (ADR-M022). Implemented by the
/// Mortgages module, so the Dashboard never sees its database or domain types.
/// </summary>
public interface IMortgageSummaryService
{
    /// <summary>
    /// Approved (not yet signed), Active and Delinquent mortgages: Delinquent first, then Active, then Approved,
    /// newest first within each. Rejected and Closed ones are left out. Empty when the user has none.
    /// </summary>
    Task<IReadOnlyList<MortgageSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// One mortgage on SCR-05 ("Principal: EUR 185,420.00 | Rate: 4.15% (Var) | Next: EUR 942.10"). Money is in EUR,
/// rates are fractions (0.0415 for 4.15 %).
/// </summary>
/// <param name="State">The lifecycle state name: <c>Approved</c>, <c>Active</c> or <c>Delinquent</c> (ADR-M006).</param>
/// <param name="RateType"><c>Fixed</c> or <c>Variable</c>; null until chosen (SCR-08).</param>
/// <param name="RemainingPrincipal">Still to repay; the full loan until it is signed.</param>
/// <param name="NextDueDate">The oldest unpaid installment's due date (an overdue one for a Delinquent mortgage); null before signing.</param>
/// <param name="NextInstallmentAmount">That installment's amount; null before signing.</param>
/// <param name="OverdueAmount">The total of overdue installments; 0 unless Delinquent.</param>
public sealed record MortgageSummary(
    Guid MortgageId,
    string State,
    string? RateType,
    decimal? AnnualRate,
    decimal PrincipalAmount,
    decimal RemainingPrincipal,
    decimal? MonthlyPayment,
    int RemainingTermMonths,
    DateOnly? NextDueDate,
    decimal? NextInstallmentAmount,
    decimal OverdueAmount);
