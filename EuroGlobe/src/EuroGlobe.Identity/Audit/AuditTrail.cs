using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Audit;

/// <summary>One audit entry as the demo/admin endpoint shows it.</summary>
public sealed class AuditEntryView
{
    public required long Sequence { get; init; }

    public Guid? UserId { get; init; }

    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public required string EntityId { get; init; }

    public string? Details { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public required string Hash { get; init; }
}

/// <summary>The result of re-checking the whole hash chain.</summary>
public sealed class AuditVerification
{
    public required bool Valid { get; init; }

    public required long EntriesChecked { get; init; }

    /// <summary>The first entry whose hash or link doesn't match, or <c>null</c> when the chain is intact.</summary>
    public long? FirstBrokenSequence { get; init; }
}

/// <summary>Reading the audit log and proving it hasn't been changed (ADR-S005).</summary>
public interface IAuditTrail
{
    /// <summary>The newest entries first, optionally only one user's.</summary>
    Task<IReadOnlyList<AuditEntryView>> ListAsync(Guid? userId, int take, CancellationToken cancellationToken);

    /// <summary>Recomputes every hash from the first entry and checks each link to the one before.</summary>
    Task<AuditVerification> VerifyAsync(CancellationToken cancellationToken);
}

internal sealed class AuditTrail(AuditDbContext db) : IAuditTrail
{
    public async Task<IReadOnlyList<AuditEntryView>> ListAsync(Guid? userId, int take, CancellationToken cancellationToken)
    {
        var entries = db.Entries.AsNoTracking();
        if (userId is { } id)
        {
            entries = entries.Where(e => e.UserId == id);
        }

        return await entries
            .OrderByDescending(e => e.Sequence)
            .Take(take)
            .Select(e => new AuditEntryView
            {
                Sequence = e.Sequence,
                UserId = e.UserId,
                Action = e.Action,
                EntityType = e.EntityType,
                EntityId = e.EntityId,
                Details = e.Details,
                OccurredAt = e.OccurredAt,
                Hash = e.Hash,
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<AuditVerification> VerifyAsync(CancellationToken cancellationToken)
    {
        var expectedPrevious = AuditHash.Genesis;
        long count = 0;

        await foreach (var entry in db.Entries.AsNoTracking().OrderBy(e => e.Sequence).AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            count++;
            if (entry.PreviousHash != expectedPrevious || entry.Hash != AuditHash.Compute(entry.PreviousHash, entry))
            {
                return new AuditVerification { Valid = false, EntriesChecked = count, FirstBrokenSequence = entry.Sequence };
            }

            expectedPrevious = entry.Hash;
        }

        return new AuditVerification { Valid = true, EntriesChecked = count };
    }
}
