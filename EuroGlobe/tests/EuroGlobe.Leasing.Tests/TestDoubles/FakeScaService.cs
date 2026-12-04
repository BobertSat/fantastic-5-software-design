using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal sealed class FakeScaService : IScaService
{
    public const string ValidCode = "123456";

    private int _calls;

    public TimeSpan Delay { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public async Task<bool> VerifyTotpAsync(Guid userId, string totpCode, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        return totpCode == ValidCode;
    }
}
