using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Http;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

// Stands in for the Identity module's login-token user in API tests: the test names the user in a test-only header.
internal sealed class TestHeaderCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string HeaderName = "X-Test-User-Id";

    public Guid? UserId =>
        Guid.TryParse(accessor.HttpContext?.Request.Headers[HeaderName].ToString(), out var id) ? id : null;
}
