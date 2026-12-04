using EuroGlobe.Contracts.Time;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    private readonly Lock _lock = new();
    private DateTimeOffset _utcNow = utcNow;

    // Locked because concurrent tests read it from several threads.
    public DateTimeOffset UtcNow
    {
        get { lock (_lock) { return _utcNow; } }
        set { lock (_lock) { _utcNow = value; } }
    }
}
