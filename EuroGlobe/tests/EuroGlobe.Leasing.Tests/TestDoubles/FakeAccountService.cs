using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal sealed record RecordedDebit(Guid AccountId, IReadOnlyList<LedgerLine> Lines, Guid? Reference)
{
    public decimal Amount => Lines.Sum(l => l.Amount);
}

// In-memory accounts with real balances, refusing debits with the accounts module's AccountOperationException codes.
internal sealed class FakeAccountService(List<string>? calls = null) : IAccountService
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, decimal> _balances = [];
    private readonly List<AccountSummary> _accounts = [];
    private readonly List<RecordedDebit> _debits = [];

    public Exception? DebitFailure { get; set; }

    public Exception? BalanceFailure { get; set; }

    public Action? OnDebit { get; set; }

    public IReadOnlyList<RecordedDebit> Debits
    {
        get { lock (_lock) { return [.. _debits]; } }
    }

    public Guid AddAccount(Guid ownerId, decimal balance, string currency = "EUR", string type = "Individual")
    {
        var id = Guid.NewGuid();
        lock (_lock)
        {
            _balances[id] = balance;
            _accounts.Add(new AccountSummary(id, ownerId, "LT000000000000000000", currency, type, balance, balance, "Active"));
        }

        return id;
    }

    public void SetBalance(Guid accountId, decimal balance)
    {
        lock (_lock) { _balances[accountId] = balance; }
    }

    public decimal BalanceOf(Guid accountId)
    {
        lock (_lock) { return _balances[accountId]; }
    }

    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        calls?.Add("balance");
        return BalanceFailure is { } failure ? Task.FromException<decimal>(failure) : Task.FromResult(BalanceOf(accountId));
    }

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        Task.FromResult(BalanceOf(accountId));

    public Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Same rule as the accounts module: every line must be a positive amount.
        if (lines.Count == 0 || lines.Any(l => l.Amount <= 0))
        {
            throw new AccountOperationException(AccountOperationException.ValidationFailed, "Amount must be positive.");
        }

        if (DebitFailure is { } failure)
        {
            throw failure;
        }

        lock (_lock)
        {
            var amount = lines.Sum(l => l.Amount);
            if (!_balances.TryGetValue(accountId, out var balance))
            {
                throw new AccountOperationException(AccountOperationException.AccountNotFound, $"Account {accountId} was not found.");
            }

            if (_accounts.Single(a => a.Id == accountId).Type == "Group")
            {
                throw new AccountOperationException(AccountOperationException.GroupAccountDebit, $"Account {accountId} is a group account.");
            }

            if (balance < amount)
            {
                throw new AccountOperationException(AccountOperationException.InsufficientFunds, $"Insufficient funds: requested {amount:0.00}, available {balance:0.00}.");
            }

            _balances[accountId] = balance - amount;
            _debits.Add(new RecordedDebit(accountId, lines, reference));
        }

        OnDebit?.Invoke();
        return Task.CompletedTask;
    }

    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) =>
        DebitAsync(accountId, [new LedgerLine(amount, LedgerEntryType.Withdrawal, description)], null, cancellationToken);

    public Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<AccountSummary>>(_accounts.Where(a => a.OwnerId == userId).ToList());
        }
    }

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency, string totpCode, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
