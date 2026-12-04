using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;

namespace EuroGlobe.Identity.Tests.Fakes;

internal sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;
}

/// <summary>A <see cref="TimeProvider"/> whose "now" the test sets, for token expiry.</summary>
internal sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => UtcNow;
}

internal sealed record AuditEntry(Guid? UserId, string Action, string EntityType, string EntityId, string? Details);

internal sealed class RecordingAuditLog : IAuditLog
{
    private readonly ConcurrentQueue<AuditEntry> _entries = new();

    public IReadOnlyList<AuditEntry> Entries => _entries.ToList();

    public Task LogAsync(Guid? userId, string action, string entityType, string entityId, string? details = null, CancellationToken cancellationToken = default)
    {
        _entries.Enqueue(new AuditEntry(userId, action, entityType, entityId, details));
        return Task.CompletedTask;
    }
}
