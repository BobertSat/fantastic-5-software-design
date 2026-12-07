using EuroGlobe.Mortgages.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace EuroGlobe.Mortgages.Persistence;

internal static class MortgagesDbSaving
{
    /// <summary>
    /// Saves, turning a lost race into 409 <c>CONCURRENT_UPDATE</c>. Two guards can detect it: the row's <c>xmin</c>
    /// (<see cref="DbUpdateConcurrencyException"/>) or a unique index such as the per-mortgage transition number,
    /// when both writers add the "next" transition (PostgreSQL 23505).
    /// </summary>
    public static async Task SaveOrConflictAsync(this MortgagesDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new MortgageConcurrencyException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new MortgageConcurrencyException();
        }
    }
}

/// <summary>
/// EF Core interceptors registered in DI under this marker are added to <see cref="MortgagesDbContext"/>. Used by
/// tests to simulate database failures (e.g. a failed commit after money moved, ADR-M016).
/// </summary>
public interface IMortgagesDbInterceptor : IInterceptor;
