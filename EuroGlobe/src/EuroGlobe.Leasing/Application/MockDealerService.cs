using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Application;

// Stands in for the dealer (ADR-L003). It doesn't reserve or reduce stock, so the demo catalog never runs out.
internal sealed class MockDealerService : IDealerService
{
    internal const string UnavailableReason = "Dealer: vehicle not available";

    public Task<CheckResult> ConfirmVehicleAvailabilityAsync(Vehicle vehicle, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(vehicle.Stock > 0 ? CheckResult.Pass() : CheckResult.Fail(UnavailableReason));
    }
}
