using EuroGlobe.Api.Controllers.Demo;
using EuroGlobe.Mortgages.Euribor;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Mortgages;

/// <summary>
/// Demo tool (ADR-J006, ADR-M011): Euribor is a configurable value, not a live feed. Setting it recalculates every
/// variable-rate mortgage (Observer, spec §6.2).
/// </summary>
[DemoAdminEndpoint]
[Route("api/admin/euribor")]
public sealed class AdminEuriborController(IEuriborService euribor) : MortgageControllerBase
{
    internal const string AdminActor = "admin";

    /// <summary>The current Euribor and the last 20 values set.</summary>
    [HttpGet]
    [ProducesResponseType<EuriborOverview>(StatusCodes.Status200OK)]
    public Task<EuriborOverview> Get(CancellationToken cancellationToken) => euribor.GetAsync(cancellationToken);

    /// <summary>Sets Euribor and recalculates the installments of all variable-rate mortgages.</summary>
    [HttpPut]
    [ProducesResponseType<EuriborUpdateResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<EuriborUpdateResult> Set(SetEuriborRequest request, CancellationToken cancellationToken) =>
        euribor.SetAsync(request, AdminActor, cancellationToken);
}
