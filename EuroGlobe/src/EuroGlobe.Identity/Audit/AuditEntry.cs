using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EuroGlobe.Identity.Audit;

/// <summary>
/// One row of the append-only audit log (table <c>audit.audit_entries</c>; spec §3.4 "Immutable Audit Logs").
/// Each entry carries the hash of the previous one, so changing or removing any old entry breaks the chain (ADR-S005).
/// </summary>
internal sealed class AuditEntry
{
    /// <summary>Assigned by the database, strictly increasing: the order of the chain.</summary>
    public long Sequence { get; set; }

    public Guid? UserId { get; set; }

    public string Action { get; set; } = "";

    public string EntityType { get; set; } = "";

    public string EntityId { get; set; } = "";

    public string? Details { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public string PreviousHash { get; set; } = "";

    public string Hash { get; set; } = "";
}

/// <summary>SHA-256 over the previous hash and every field of an entry (ADR-S005).</summary>
internal static class AuditHash
{
    /// <summary>The "previous hash" of the very first entry.</summary>
    public static readonly string Genesis = new('0', 64);

    public static string Compute(string previousHash, AuditEntry entry)
    {
        // A JSON array keeps the fields apart, so "ab" + "c" and "a" + "bc" can never hash the same.
        var canonical = JsonSerializer.Serialize(new object?[]
        {
            previousHash,
            entry.UserId,
            entry.Action,
            entry.EntityType,
            entry.EntityId,
            entry.Details,
            entry.OccurredAt.UtcDateTime.ToString("O"),
        });

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>PostgreSQL keeps microseconds; .NET has 100 ns ticks. Hash exactly what will be stored.</summary>
    public static DateTimeOffset ToStoredPrecision(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
    }
}
