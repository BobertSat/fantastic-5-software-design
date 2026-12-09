using EuroGlobe.Api.Controllers.Demo;
using EuroGlobe.Mortgages.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Mortgages;

/// <summary>Demo/admin tools for mortgages (ADR-J006, ADR-M010).</summary>
[DemoAdminEndpoint]
[Route("api/admin/mortgages")]
public sealed class AdminMortgagesController(IMortgageRepaymentService repayments) : MortgageControllerBase
{
    /// <summary>Ends a Delinquent mortgage now (Closed, Terminated). 409 in any other state.</summary>
    [HttpPost("{id:guid}/terminate")]
    [ProducesResponseType<MortgageDetails>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<MortgageDetails> Terminate(Guid id, CancellationToken cancellationToken) =>
        repayments.TerminateAsync(id, cancellationToken);
}
