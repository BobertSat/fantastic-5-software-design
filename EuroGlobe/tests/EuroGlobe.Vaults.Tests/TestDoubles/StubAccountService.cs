using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

// Records the gateway's calls and throws what a test asks for; for the gateway's mapping tests.
internal sealed class StubAccountService : IAccountService
{
    public Exception? Failure { get; set; }

    public List<string> Calls { get; } = [];

    public AccountSummary GroupAccount { get; } =
        new(Guid.NewGuid(), Guid.NewGuid(), "LT121000011101001000", "EUR", "Group", 0m, 0m, "Active");

    public decimal Balance { get; set; } = 1_850m;

    public decimal Available { get; set; } = 950m;

    public Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default) =>
        Run($"open {ownerId} {currency}", GroupAccount);

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => Run($"balance {accountId}", Balance);

    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => Run($"available {accountId}", Available);

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => Run($"reserve {accountId} {amount}", 0);

    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => Run($"release {accountId} {amount}", 0);

    public Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) =>
        Run($"transfer {fromAccountId} {toIban} {amount} {reference}", reference);

    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency, string totpCode, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    private Task<T> Run<T>(string call, T result)
    {
        Calls.Add(call);
        return Failure is null ? Task.FromResult(result) : Task.FromException<T>(Failure);
    }
}
