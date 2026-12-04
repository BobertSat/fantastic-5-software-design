using EuroGlobe.Vaults.Application;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

internal sealed class FakeCurrentUser : ICurrentUser
{
    public Guid? UserId { get; set; }
}
