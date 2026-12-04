using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal sealed record AuditEntry(Guid? UserId, string Action, string EntityType, string EntityId, string? Details);

internal sealed class FakeAuditLog : IAuditLog
{
    private readonly Lock _lock = new();
    private readonly List<AuditEntry> _entries = [];

    public IReadOnlyList<AuditEntry> Entries
    {
        get { lock (_lock) { return [.. _entries]; } }
    }

    public Task LogAsync(Guid? userId, string action, string entityType, string entityId, string? details = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            _entries.Add(new AuditEntry(userId, action, entityType, entityId, details));
        }

        return Task.CompletedTask;
    }
}
