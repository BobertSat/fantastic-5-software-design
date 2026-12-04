using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal sealed class FakeInsuranceService(List<string> calls) : IInsuranceService
{
    public CheckResult Result { get; set; } = CheckResult.Pass();

    public Task<CheckResult> ValidateInsuranceAsync(LeasingContract contract, CancellationToken cancellationToken = default)
    {
        calls.Add("insurer");
        return Task.FromResult(Result);
    }
}

internal sealed class FakeDealerService(List<string> calls) : IDealerService
{
    public CheckResult Result { get; set; } = CheckResult.Pass();

    public Task<CheckResult> ConfirmVehicleAvailabilityAsync(Vehicle vehicle, CancellationToken cancellationToken = default)
    {
        calls.Add("dealer");
        return Task.FromResult(Result);
    }
}
