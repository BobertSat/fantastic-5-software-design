using System.Collections.Concurrent;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Http;
using EuroGlobe.Contracts.Time;
using System.Data.Common;
using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore.Diagnostics;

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

/// <summary>Stands in for member 2's account module, with balances and a ledger so money movement can be checked.</summary>
internal sealed class FakeAccountService : IAccountService
{
    private readonly ConcurrentDictionary<Guid, AccountSummary> _accounts = new();
    private readonly ConcurrentQueue<LedgerEntry> _ledger = new();

    public IReadOnlyList<LedgerEntry> Ledger => _ledger.ToList();

    /// <summary>When set, the next credit throws this account error and moves nothing.</summary>
    public string? FailNextCreditWith { get; set; }

    public Guid AddAccount(Guid ownerId, string status = "Active", string currency = "EUR", decimal balance = 0m)
    {
        var id = Guid.NewGuid();
        _accounts[id] = new AccountSummary(id, ownerId, "LT00TEST" + id.ToString("N")[..8], currency, "Individual", balance, balance, status);
        return id;
    }

    public decimal BalanceOf(Guid accountId) => _accounts[accountId].Balance;

    /// <summary>When set, the next debit throws this account error and moves nothing.</summary>
    public string? FailNextDebitWith { get; set; }

    public void SetBalance(Guid accountId, decimal balance) =>
        _accounts.AddOrUpdate(accountId, _ => throw new InvalidOperationException("No account."), (_, a) => a with { Balance = balance, AvailableBalance = balance });

    public Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AccountSummary>>(_accounts.Values.Where(a => a.OwnerId == userId).ToList());

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => Task.FromResult(_accounts[accountId].Balance);

    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => Task.FromResult(_accounts[accountId].AvailableBalance);

    public Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
    {
        if (FailNextCreditWith is { } code)
        {
            FailNextCreditWith = null;
            throw new AccountOperationException(code, "Simulated account failure.");
        }

        Move(accountId, amount, description);
        return Task.CompletedTask;
    }

    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
    {
        ThrowIfDebitFails();
        if (_accounts[accountId].AvailableBalance < amount)
        {
            throw new AccountOperationException(AccountOperationException.InsufficientFunds, "Not enough money.");
        }

        Move(accountId, -amount, description);
        return Task.CompletedTask;
    }

    private void Move(Guid accountId, decimal amount, string description)
    {
        _accounts.AddOrUpdate(accountId, _ => throw new AccountOperationException(AccountOperationException.AccountNotFound, "No account."),
            (_, a) => a with { Balance = a.Balance + amount, AvailableBalance = a.AvailableBalance + amount });
        _ledger.Enqueue(new LedgerEntry(accountId, amount, description));
    }

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    /// <summary>All or nothing, one ledger entry per line (like member 2's implementation).</summary>
    public Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDebitFails();
        if (_accounts[accountId].AvailableBalance < lines.Sum(l => l.Amount))
        {
            throw new AccountOperationException(AccountOperationException.InsufficientFunds, "Not enough money.");
        }

        foreach (var line in lines)
        {
            Move(accountId, -line.Amount, line.Description);
        }

        return Task.CompletedTask;
    }

    private void ThrowIfDebitFails()
    {
        if (FailNextDebitWith is { } code)
        {
            FailNextDebitWith = null;
            throw new AccountOperationException(code, "Simulated account failure.");
        }
    }

    public Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency, string totpCode, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

/// <summary>Positive = credit, negative = debit.</summary>
internal sealed record LedgerEntry(Guid AccountId, decimal Amount, string Description);

/// <summary>Accepts exactly <see cref="ValidCode"/>.</summary>
internal sealed class FakeScaService : IScaService
{
    public const string ValidCode = "246810";

    public int Calls { get; private set; }

    public Task<bool> VerifyTotpAsync(Guid userId, string totpCode, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(totpCode == ValidCode);
    }
}

/// <summary>Makes the next transaction commit fail, as if the database connection dropped (ADR-M016).</summary>
internal sealed class FailingCommitInterceptor : DbTransactionInterceptor, IMortgagesDbInterceptor
{
    public bool FailNextCommit { get; set; }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (FailNextCommit)
        {
            FailNextCommit = false;
            throw new InvalidOperationException("Simulated commit failure.");
        }

        return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }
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

/// <summary>Member 1's KYC status, switchable per test.</summary>
internal sealed class SwitchableKycGate : IKycStatusService
{
    public bool Verified { get; set; } = true;

    public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(Verified);
}

/// <summary>
/// Test-only stand-in for member 1's token-based <see cref="ICurrentUser"/>: the user id comes from the
/// <c>X-User-Id</c> header, so endpoint tests don't need to register and log in. The end-to-end tests use the
/// real login instead (<c>RealModulesEndToEndTests</c>).
/// </summary>
internal sealed class HeaderCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public const string Header = "X-User-Id";

    public Guid? UserId =>
        Guid.TryParse(httpContextAccessor.HttpContext?.Request.Headers[Header].ToString(), out var id) ? id : null;
}
