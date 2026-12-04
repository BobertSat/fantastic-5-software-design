using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.JsonWebTokens;

namespace EuroGlobe.Identity.Security;

/// <summary>
/// The shared <see cref="ICurrentUser"/> (ADR-S001): the <c>sub</c> claim of a valid login token. The JWT bearer
/// handler has already rejected expired, tampered or foreign tokens, so an unauthenticated request has no user.
/// </summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            var user = httpContextAccessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
            {
                return null;
            }

            return Guid.TryParse(user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;
        }
    }
}
