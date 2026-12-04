using System.Security.Claims;
using EuroGlobe.Vaults.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace EuroGlobe.Vaults.Application;

// The vaults module's own placeholder until member 1 publishes a shared current-user contract (ADR-M017, ADR-V002).
public interface ICurrentUser
{
    Guid? UserId { get; }

    Guid RequireUserId() => UserId ?? throw new VaultUnauthenticatedException();
}

// The sub / name-identifier claim; in Development only, also an X-User-Id header (same as the mortgages module).
internal sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor, IHostEnvironment environment) : ICurrentUser
{
    public const string DevelopmentHeader = "X-User-Id";

    public Guid? UserId
    {
        get
        {
            var context = httpContextAccessor.HttpContext;
            if (context is null)
            {
                return null;
            }

            var claim = context.User.FindFirstValue("sub") ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (Guid.TryParse(claim, out var fromClaim))
            {
                return fromClaim;
            }

            if (environment.IsDevelopment()
                && Guid.TryParse(context.Request.Headers[DevelopmentHeader].ToString(), out var fromHeader))
            {
                return fromHeader;
            }

            return null;
        }
    }
}
