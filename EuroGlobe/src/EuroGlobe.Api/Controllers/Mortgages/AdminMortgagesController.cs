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
    /// <param name="id">The mortgage id.</param>
    [HttpPost("{id:guid}/terminate")]
    [ProducesResponseType<MortgageDetails>(StatusCodes.Status200OK)]
    [ProblemResponse(StatusCodes.Status404NotFound)]
    [ProblemResponse(StatusCodes.Status409Conflict)]
    public Task<MortgageDetails> Terminate(Guid id, CancellationToken cancellationToken) =>
        repayments.TerminateAsync(id, cancellationToken);
}
