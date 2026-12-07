using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Accounts.Persistence;

// Insert-only: the ledger is never changed or deleted; a correction is a new entry (ADR-A002).
internal sealed class EfTransactionRepository(AccountsDbContext db) : ITransactionRepository
{
    public async Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default)
    {
        // Numbered per account in code: EF Core inserts rows of one save in key order, not in the order they were added.
        var account = db.Accounts.Local.FirstOrDefault(a => a.Id == transaction.AccountId)
            ?? await db.Accounts.FirstAsync(a => a.Id == transaction.AccountId, cancellationToken);
        var last = db.Entry(account).Property<long>(AccountsDbContext.LastLedgerSequence);
        last.CurrentValue++;

        db.Transactions.Add(transaction);
        db.Entry(transaction).Property<long>(AccountsDbContext.Sequence).CurrentValue = last.CurrentValue;
    }

    public async Task<IReadOnlyList<Transaction>> ListByAccountAsync(Guid accountId, int take = 100, int skip = 0,
        bool newestFirst = false, CancellationToken cancellationToken = default)
    {
        var entries = db.Transactions.AsNoTracking().Where(t => t.AccountId == accountId);
        return await (newestFirst
                ? entries.OrderByDescending(t => EF.Property<long>(t, AccountsDbContext.Sequence))
                : entries.OrderBy(t => EF.Property<long>(t, AccountsDbContext.Sequence)))
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> HasReferenceAsync(Guid accountId, Guid reference, CancellationToken cancellationToken = default)
        => db.Transactions.AnyAsync(t => t.AccountId == accountId && t.Reference == reference, cancellationToken);
}
