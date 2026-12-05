using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Investments.Tests.TestDoubles;

internal sealed class FakeKycStatusService : IKycStatusService
{
    public ConcurrentDictionary<Guid, bool> Verified { get; } = new();

    public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Verified.TryGetValue(userId, out var verified) && verified);
}
