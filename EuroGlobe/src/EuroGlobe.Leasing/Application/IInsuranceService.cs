using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Application;

internal interface IInsuranceService
{
    Task<CheckResult> ValidateInsuranceAsync(LeasingContract contract, CancellationToken cancellationToken = default);
}

