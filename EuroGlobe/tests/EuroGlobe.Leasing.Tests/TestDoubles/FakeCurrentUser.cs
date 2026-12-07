using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal sealed class FakeCurrentUser : ICurrentUser
{
    public Guid? UserId { get; set; }
}
