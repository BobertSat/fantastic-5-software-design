using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Investments.Tests.TestDoubles;

// Like Identity's TotpScaService: a code works once. "000000" is always wrong.
internal sealed class FakeScaService : IScaService
{
    public const string WrongCode = "000000";

    private readonly ConcurrentDictionary<(Guid, string), bool> _used = new();

    public ConcurrentQueue<(Guid UserId, string Code)> Calls { get; } = new();

    public Task<bool> VerifyTotpAsync(Guid userId, string totpCode, CancellationToken cancellationToken = default)
    {
        Calls.Enqueue((userId, totpCode));
        return Task.FromResult(totpCode != WrongCode && _used.TryAdd((userId, totpCode), true));
    }
}
