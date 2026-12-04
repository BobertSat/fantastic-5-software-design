using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

internal sealed class FakeScaService : IScaService
{
    public const string ValidCode = "123456";

    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public Task<bool> VerifyTotpAsync(Guid userId, string totpCode, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(totpCode == ValidCode);
    }
}
