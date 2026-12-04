using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Application;

// Stands in for the external insurer (ADR-L003): it only refuses cars above the insurable value.
internal sealed class MockInsuranceService(LeasingOptions options) : IInsuranceService
{
    internal const string DeclinedReason = "Insurer declined: vehicle value above insurable limit";

    public Task<CheckResult> ValidateInsuranceAsync(LeasingContract contract, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contract);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(contract.VehiclePrice > options.Mocks.MaxInsurableVehiclePrice
            ? CheckResult.Fail(DeclinedReason)
            : CheckResult.Pass());
    }
}
