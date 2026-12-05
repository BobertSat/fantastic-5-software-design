using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EuroGlobe.Investments.Persistence;

// Round-ups and buys of one user change the same portfolio row and holdings. Without a lock, parallel writers keep
// failing each other's optimistic checks (xmin, unique index) and can run out of retries (ADR-I008).
// A transaction-scoped advisory lock per user makes them wait in line instead; other users are not affected.
internal static class PortfolioLock
{
    // The lock is released when the returned transaction commits or is disposed.
    public static async Task<IDbContextTransaction> BeginAsync(InvestmentsDbContext db, Guid userId, CancellationToken cancellationToken = default)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var key = BitConverter.ToInt64(userId.ToByteArray(), 0);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
