using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Accounts.Persistence;

internal sealed class EfAccountRepository(AccountsDbContext db) : IAccountRepository
{
    public Task<IndividualAccount?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => db.Accounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public Task<IndividualAccount?> GetByIbanAsync(string iban, CancellationToken cancellationToken = default)
        => db.Accounts.FirstOrDefaultAsync(a => a.Iban == iban, cancellationToken);

    public async Task<IReadOnlyList<IndividualAccount>> ListByOwnerAsync(Guid ownerId, CancellationToken cancellationToken = default)
        => await db.Accounts.Where(a => a.OwnerId == ownerId).OrderBy(a => a.CreatedAt).ToListAsync(cancellationToken);

    public async Task AddAsync(IndividualAccount account, CancellationToken cancellationToken = default)
    {
        db.Accounts.Add(account);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task UpdateAsync(IndividualAccount account, CancellationToken cancellationToken = default)
        => db.SaveChangesAsync(cancellationToken);
}
