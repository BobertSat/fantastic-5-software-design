namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// A user's running car leases for the SCR-05 "Active products at a glance" card (ADR-L007). Implemented by the
/// Leasing module, so the Dashboard never sees its database or domain types.
/// </summary>
public interface ILeasingSummaryService
{
    /// <summary>
    /// Active contracts only, the next billing date soonest first. Draft quotes, Rejected and Closed contracts are
    /// left out. Empty when the user has none.
    /// </summary>
    Task<IReadOnlyList<LeasingSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// One lease on SCR-05 ("Audi Q4 e-tron | Monthly: EUR 429.00 | Next Due: 2026-11-28"). Money is in EUR.
/// </summary>
/// <param name="State">The contract state name; always <c>Active</c> today (ADR-L001).</param>
/// <param name="MonthlyFee">The monthly fee including insurance and add-ons.</param>
/// <param name="NextBillingDate">When the billing job takes the next monthly fee (ADR-L005).</param>
public sealed record LeasingSummary(
    Guid ContractId,
    string VehicleModel,
    string State,
    decimal MonthlyFee,
    DateOnly? NextBillingDate);
