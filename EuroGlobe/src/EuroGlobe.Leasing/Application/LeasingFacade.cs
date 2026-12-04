using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Application;

/// <summary>
/// Facade pattern (spec 4.2 Fig. 2, 6.5 Fig. 10): one call runs the balance, insurer and dealer checks in that
/// order and stops at the first failure. It only decides; it never changes the contract or moves money.
/// </summary>
internal sealed class LeasingFacade(IAccountService accounts, IInsuranceService insurer, IDealerService dealer)
{
    internal const string InsufficientBalanceReason = "Insufficient balance for the down payment and first payment";

    public async Task<ApprovalDecision> ApproveLeasingAsync(LeasingContract contract, Vehicle vehicle, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(vehicle);
        if (vehicle.Id != contract.VehicleId)
        {
            throw new ArgumentException("The vehicle is not the one on the contract.", nameof(vehicle));
        }

        var available = await accounts.GetAvailableBalanceAsync(contract.AccountId, cancellationToken);
        if (available < contract.DownPayment + contract.MonthlyFee)
        {
            return new ApprovalDecision(false, InsufficientBalanceReason);
        }

        var insurance = await insurer.ValidateInsuranceAsync(contract, cancellationToken);
        if (!insurance.Approved)
        {
            return new ApprovalDecision(false, insurance.Reason);
        }

        var availability = await dealer.ConfirmVehicleAvailabilityAsync(vehicle, cancellationToken);
        return availability.Approved
            ? new ApprovalDecision(true, null)
            : new ApprovalDecision(false, availability.Reason);
    }
}
