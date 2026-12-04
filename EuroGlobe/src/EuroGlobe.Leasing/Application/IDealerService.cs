using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Application;

internal interface IDealerService
{
    Task<CheckResult> ConfirmVehicleAvailabilityAsync(Vehicle vehicle, CancellationToken cancellationToken = default);
}

