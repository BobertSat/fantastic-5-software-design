using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Domain;
using Microsoft.AspNetCore.Mvc;

namespace EuroGlobe.Api.Controllers.Identity;

/// <summary>Login and the 2FA setup (spec §9.2, §9.3, SCR-02). Thin: the module does the work.</summary>
[Route("api/auth")]
public sealed class AuthController : IdentityControllerBase
{
    /// <summary>
    /// Returns a login token to send as <c>Authorization: Bearer &lt;token&gt;</c> (ADR-S002). Wrong email and
    /// wrong password give the same 401 <c>INVALID_CREDENTIALS</c>. Once 2FA is set up, <c>totpCode</c> is
    /// required too: 401 <c>TWO_FACTOR_REQUIRED</c> or <c>INVALID_TWO_FACTOR_CODE</c> (ADR-S004).
    /// </summary>
    [HttpPost("login")]
    [ProducesResponseType<LoginResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<LoginResult> Login(LoginRequest request, [FromServices] IAuthService auth, CancellationToken cancellationToken) =>
        auth.LoginAsync(request, cancellationToken);

    /// <summary>SCR-02, step 1: a new secret for the authenticator app (setup key + QR link).</summary>
    [HttpPost("2fa/setup")]
    [ProducesResponseType<TwoFactorSetup>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<TwoFactorSetup> BeginTwoFactorSetup(
        [FromServices] ICurrentUser currentUser, [FromServices] ITwoFactorService twoFactor, CancellationToken cancellationToken) =>
        twoFactor.BeginSetupAsync(RequireUser(currentUser), cancellationToken);

    /// <summary>
    /// SCR-02, step 2 ("Verify &amp; Finish Onboarding"): the first code from the app turns 2FA on and makes a
    /// Pending user Verified. Wrong code: 422 <c>INVALID_TWO_FACTOR_CODE</c>. A Pending user who hasn't uploaded
    /// the documents of their track: 422 <c>KYC_DOCUMENTS_MISSING</c>, checked before the code.
    /// </summary>
    [HttpPost("2fa/confirm")]
    [ProducesResponseType<TwoFactorStatus>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public Task<TwoFactorStatus> ConfirmTwoFactorSetup(ConfirmTwoFactorRequest request,
        [FromServices] ICurrentUser currentUser, [FromServices] ITwoFactorService twoFactor, CancellationToken cancellationToken) =>
        twoFactor.ConfirmSetupAsync(RequireUser(currentUser), request, cancellationToken);

    private static Guid RequireUser(ICurrentUser currentUser) => currentUser.UserId ?? throw new IdentityUnauthenticatedException();
}
