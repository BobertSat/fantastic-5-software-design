using EuroGlobe.Accounts.Domain;

namespace EuroGlobe.Accounts.Repositories;

public interface ITransactionRepository
{
    // Stored together with the next IAccountRepository.UpdateAsync of that account (one database save).
    Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Transaction>> ListByAccountAsync(
        Guid accountId,
        int take = 100,
        int skip = 0,
        CancellationToken cancellationToken = default);

    Task<bool> HasReferenceAsync(Guid accountId, Guid reference, CancellationToken cancellationToken = default);
}