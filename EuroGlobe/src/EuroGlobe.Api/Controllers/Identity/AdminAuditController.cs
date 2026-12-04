using EuroGlobe.Api.Controllers.Demo;
using EuroGlobe.Identity.Audit;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Identity;

/// <summary>
/// Demo tools for the audit log (ADR-S005): read the newest entries and prove the hash chain is intact. Exists only
/// with <c>Demo:EnableAdminEndpoints=true</c> in Development (ADR-J006), since there is no admin role yet.
/// </summary>
[ApiController]
[DemoAdminEndpoint]
[Route("api/admin/audit")]
public sealed class AdminAuditController(IAuditTrail trail) : ControllerBase
{
    internal const int DefaultTake = 50;
    internal const int MaxTake = 500;

    /// <summary>The newest entries first. <paramref name="take"/> defaults to 50 and is capped at 500.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AuditEntryView>>(StatusCodes.Status200OK)]
    public Task<IReadOnlyList<AuditEntryView>> List([FromQuery] Guid? userId, [FromQuery] int take, CancellationToken cancellationToken) =>
        trail.ListAsync(userId, take < 1 ? DefaultTake : Math.Min(take, MaxTake), cancellationToken);

    /// <summary>Recomputes every hash; <c>valid: false</c> names the first entry that was changed.</summary>
    [HttpGet("verify")]
    [ProducesResponseType<AuditVerification>(StatusCodes.Status200OK)]
    public Task<AuditVerification> Verify(CancellationToken cancellationToken) => trail.VerifyAsync(cancellationToken);
}
