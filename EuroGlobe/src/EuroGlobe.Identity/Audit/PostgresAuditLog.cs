using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Audit;

/// <summary>
/// The shared <see cref="IAuditLog"/> (spec §3.4), replacing the Accounts module's console log when a database is
/// configured (ADR-S005). Writers take turns, so every entry links to the one written just before it.
/// </summary>
internal sealed class PostgresAuditLog(AuditDbContext db, IClock clock) : IAuditLog
{
    public async Task LogAsync(Guid? userId, string action, string entityType, string entityId, string? details = null,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // EXCLUSIVE still lets readers in, but only one writer at a time, so two entries can't share a predecessor.
        await db.Database.ExecuteSqlRawAsync(
            $"LOCK TABLE {AuditDbContext.Schema}.{AuditDbContext.Table} IN EXCLUSIVE MODE", cancellationToken);

        var previousHash = await db.Entries.OrderByDescending(e => e.Sequence).Select(e => e.Hash).FirstOrDefaultAsync(cancellationToken)
            ?? AuditHash.Genesis;

        var entry = new AuditEntry
        {
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            OccurredAt = AuditHash.ToStoredPrecision(clock.UtcNow),
            PreviousHash = previousHash,
        };
        entry.Hash = AuditHash.Compute(previousHash, entry);

        db.Entries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
