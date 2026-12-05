using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Dashboard;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Dashboard;

// SCR-05: balances, investments and the yield estimate in one call (ADR-D001).
[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(ICurrentUser currentUser, IDashboardService dashboard) : ControllerBase
{
    // Always 200 for a signed-in user: a section that failed is null and listed in "unavailable".
    [HttpGet]
    [ProducesResponseType<DashboardView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId
            ? Ok(await dashboard.GetAsync(userId, cancellationToken))
            : Unauthorized();
}
