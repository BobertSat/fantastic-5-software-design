using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Accounts.Persistence;

// Insert-only: the ledger is never changed or deleted; a correction is a new entry (ADR-A002).
internal sealed class EfTransactionRepository(AccountsDbContext db) : ITransactionRepository
{
    public async Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default)
    {
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Transaction>> ListByAccountAsync(Guid accountId, int take = 100, int skip = 0,
        CancellationToken cancellationToken = default)
        => await db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == accountId)
            .OrderBy(t => EF.Property<long>(t, "Sequence"))
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<bool> HasReferenceAsync(Guid accountId, Guid reference, CancellationToken cancellationToken = default)
        => db.Transactions.AnyAsync(t => t.AccountId == accountId && t.Reference == reference, cancellationToken);
}
