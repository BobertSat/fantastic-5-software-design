using EuroGlobe.Identity.Application;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Identity;

/// <summary>Login (spec §9.2, §9.3). Thin: the module does the work.</summary>
[Route("api/auth")]
public sealed class AuthController : IdentityControllerBase
{
    /// <summary>
    /// Returns a login token to send as <c>Authorization: Bearer &lt;token&gt;</c> (ADR-S002). Wrong email and
    /// wrong password give the same 401 <c>INVALID_CREDENTIALS</c>.
    /// </summary>
    [HttpPost("login")]
    [ProducesResponseType<LoginResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<LoginResult> Login(LoginRequest request, [FromServices] IAuthService auth, CancellationToken cancellationToken) =>
        auth.LoginAsync(request, cancellationToken);
}
