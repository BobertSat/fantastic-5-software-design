using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

// Like the Identity module's service: only users marked verified are; unknown users are not.
internal sealed class FakeKycStatusService : IKycStatusService
{
    private readonly HashSet<Guid> _verified = [];
    private readonly Lock _lock = new();

    public void Verify(Guid userId)
    {
        lock (_lock)
        {
            _verified.Add(userId);
        }
    }

    public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(_verified.Contains(userId));
        }
    }
}
