using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Payments.Tests.TestDoubles;

internal sealed class FakeCardService : ICardService
{
    public Guid AccountId { get; } = Guid.NewGuid();
    public Guid UserId { get; } = Guid.NewGuid();
    public string? RejectReason { get; set; }
    public decimal? LastAmount { get; private set; }
    public List<decimal> Released { get; } = [];

    public Task<CardValidationResult> ValidateForPaymentAsync(Guid cardId, decimal amount, CancellationToken cancellationToken = default)
    {
        LastAmount = amount;
        return Task.FromResult(RejectReason is null
            ? new CardValidationResult(true, AccountId, UserId)
            : new CardValidationResult(false, Guid.Empty, Guid.Empty, RejectReason));
    }

    public Task ReleaseAsync(Guid cardId, decimal amount, CancellationToken cancellationToken = default)
    {
        Released.Add(amount);
        return Task.CompletedTask;
    }
}

internal sealed record RecordedDebit(Guid AccountId, IReadOnlyList<LedgerLine> Lines, Guid? Reference);

internal sealed class FakeAccountService : IAccountService
{
    public List<RecordedDebit> Debits { get; } = [];
    public Exception? DebitFailure { get; set; }

    public Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (DebitFailure is not null)
        {
            throw DebitFailure;
        }

        Debits.Add(new RecordedDebit(accountId, lines, reference));
        return Task.CompletedTask;
    }

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency, string totpCode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class RecordingEventBus : IEventBus
{
    public List<object> Published { get; } = [];
    public bool Fail { get; set; }

    public Task PublishAsync<TEvent>(TEvent @event) where TEvent : class
    {
        if (Fail)
        {
            throw new InvalidOperationException("Bus down.");
        }

        Published.Add(@event);
        return Task.CompletedTask;
    }

    public void Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler) where TEvent : class
        => throw new NotSupportedException();
}
