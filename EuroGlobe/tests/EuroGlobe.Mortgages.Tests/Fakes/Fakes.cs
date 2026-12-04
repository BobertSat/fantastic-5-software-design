using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Application;

namespace EuroGlobe.Mortgages.Tests.Fakes;

internal sealed class FakeClock(DateTimeOffset utcNow) : IClock
{
    private readonly Lock _lock = new();
    private DateTimeOffset _utcNow = utcNow;

    public DateTimeOffset UtcNow
    {
        get { lock (_lock) { return _utcNow; } }
        set { lock (_lock) { _utcNow = value; } }
    }
}

/// <summary>Stands in for member 2's account module; only what the mortgage module uses is implemented.</summary>
internal sealed class FakeAccountService : IAccountService
{
    private readonly ConcurrentDictionary<Guid, AccountSummary> _accounts = new();

    public Guid AddAccount(Guid ownerId, string status = "Active", string currency = "EUR", decimal balance = 0m)
    {
        var id = Guid.NewGuid();
        _accounts[id] = new AccountSummary(id, ownerId, "LT00TEST" + id.ToString("N")[..8], currency, "Individual", balance, balance, status);
        return id;
    }

    public Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AccountSummary>>(_accounts.Values.Where(a => a.OwnerId == userId).ToList());

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency, string totpCode, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed record AuditEntry(Guid? UserId, string Action, string EntityType, string EntityId, string? Details);

internal sealed class RecordingAuditLog : IAuditLog
{
    private readonly ConcurrentQueue<AuditEntry> _entries = new();

    public IReadOnlyList<AuditEntry> Entries => _entries.ToList();

    public Task LogAsync(Guid? userId, string action, string entityType, string entityId, string? details = null, CancellationToken cancellationToken = default)
    {
        _entries.Enqueue(new AuditEntry(userId, action, entityType, entityId, details));
        return Task.CompletedTask;
    }
}

internal sealed class SwitchableKycGate : IMortgageKycGate
{
    public bool Verified { get; set; } = true;

    public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(Verified);
}
