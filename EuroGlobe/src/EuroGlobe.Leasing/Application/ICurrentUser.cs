using Microsoft.AspNetCore.Http;

namespace EuroGlobe.Leasing.Application;

internal interface ICurrentUser
{
    Guid? UserId { get; }
}

// Placeholder until the identity module provides signed-in users (ADR-L004): the caller names itself in a header.
internal sealed class HeaderCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string HeaderName = "X-User-Id";

    public Guid? UserId =>
        accessor.HttpContext?.Request.Headers[HeaderName] is { Count: 1 } values
        && Guid.TryParse(values[0], out var id)
        && id != Guid.Empty
            ? id
            : null;
}
