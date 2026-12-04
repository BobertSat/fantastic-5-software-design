using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Identity;

/// <summary>Registration (spec §9.2, SCR-01A/B/C) and the signed-in user's profile. Thin: the module does the work.</summary>
[Route("api/users")]
public sealed class UsersController : IdentityControllerBase
{
    /// <summary>
    /// Registers a Local, Foreign or Business customer and runs the automated KYC checks. The user comes back
    /// Pending (next: 2FA setup, SCR-02) or Rejected with the reasons (ADR-S003).
    /// </summary>
    [HttpPost("register")]
    [ProducesResponseType<RegistrationResult>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterRequest request, [FromServices] IRegistrationService registration, CancellationToken cancellationToken)
    {
        var result = await registration.RegisterAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Me), null, result);
    }

    /// <summary>The signed-in user's profile. Needs <c>Authorization: Bearer &lt;token&gt;</c>.</summary>
    [HttpGet("me")]
    [ProducesResponseType<UserProfile>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<UserProfile> Me([FromServices] ICurrentUser currentUser, [FromServices] IAuthService auth, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new IdentityUnauthenticatedException();
        return auth.GetProfileAsync(userId, cancellationToken);
    }
}
