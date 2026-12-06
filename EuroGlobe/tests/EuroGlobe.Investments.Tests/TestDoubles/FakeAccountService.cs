using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Investments.Tests.TestDoubles;

// The part of IAccountService Investments uses: listing accounts, the all-or-nothing debit and the refund credit.
internal sealed class FakeAccountService : IAccountService
{
    private readonly Lock _gate = new();
    private readonly Queue<Exception> _failures = new();
    private readonly List<AccountSummary> _accounts = [];

    public List<(Guid AccountId, IReadOnlyList<LedgerLine> Lines, Guid? Reference)> Debits { get; } = [];

    public List<(Guid AccountId, decimal Amount, string Description)> Credits { get; } = [];

    public Exception? CreditFails { get; set; }

    // Runs at the start of every credit, e.g. to break the database while a sale is being paid out.
    public Func<Task>? OnCredit { get; set; }

    public int DebitCalls { get; private set; }

    public Exception? AlwaysFail { get; set; }

    public AccountSummary AddAccount(Guid userId, string currency = "EUR", string type = "Individual", string status = "Active", decimal balance = 100m)
    {
        var account = new AccountSummary(Guid.NewGuid(), userId, "LT00" + Guid.NewGuid().ToString("N")[..16], currency, type, balance, balance, status);
        lock (_gate)
        {
            _accounts.Add(account);
        }

        return account;
    }

    // The next debit calls throw these, in order.
    public void FailNext(params Exception[] failures)
    {
        foreach (var failure in failures)
        {
            _failures.Enqueue(failure);
        }
    }

    public Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<AccountSummary>>(_accounts.Where(a => a.OwnerId == userId).ToList());
        }
    }

    public Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            DebitCalls++;
            if (AlwaysFail is not null)
            {
                throw AlwaysFail;
            }

            if (_failures.TryDequeue(out var failure))
            {
                throw failure;
            }

            Debits.Add((accountId, lines, reference));
        }

        return Task.CompletedTask;
    }

    public async Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
    {
        if (OnCredit is not null)
        {
            await OnCredit();
        }

        lock (_gate)
        {
            if (CreditFails is not null)
            {
                throw CreditFails;
            }

            Credits.Add((accountId, amount, description));
        }
    }

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency, string totpCode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
