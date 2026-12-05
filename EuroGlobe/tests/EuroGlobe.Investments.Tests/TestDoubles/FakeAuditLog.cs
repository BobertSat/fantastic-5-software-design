using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Investments.Tests.TestDoubles;

internal sealed class FakeAuditLog : IAuditLog
{
    public ConcurrentQueue<(Guid? UserId, string Action, string EntityType, string EntityId, string? Details)> Entries { get; } = new();

    public bool Fail { get; set; }

    public Task LogAsync(Guid? userId, string action, string entityType, string entityId, string? details = null, CancellationToken cancellationToken = default)
    {
        if (Fail)
        {
            throw new InvalidOperationException("Audit store down");
        }

        Entries.Enqueue((userId, action, entityType, entityId, details));
        return Task.CompletedTask;
    }
}
