using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Accounts.Transfers;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using System.Globalization;

namespace EuroGlobe.Accounts.Services;

public sealed class AccountService(IAccountRepository accounts, ITransactionRepository ledger,
    IAuditLog audit, IScaService sca, ISepaGateway sepa, IClock clock) : IAccountService
{
    // Static: the service is scoped, so an instance lock would only cover one request.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly IAccountRepository _accounts = accounts;
    private readonly ITransactionRepository _ledger = ledger;
    private readonly IAuditLog _audit = audit;
    private readonly IClock _clock = clock;
    private readonly TransferPipeline _pipeline = new(accounts, ledger, audit, sca, sepa, clock);
    private readonly AccountManagementService _management = new(accounts, audit, clock);

    public async Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default)
        => (await RequireAsync(accountId, cancellationToken)).Balance;

    public async Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default)
        => (await RequireAsync(accountId, cancellationToken)).AvailableBalance;

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default)
        => RunLockedAsync(async () =>
        {
            var acc = await RequireAsync(accountId, cancellationToken);
            acc.Reserve(amount);
            await _accounts.UpdateAsync(acc, cancellationToken);
            await _audit.LogAsync(acc.OwnerId, "ACCOUNT_RESERVE", "Account", acc.Id.ToString(),
                $"{Fmt(amount)} {acc.Currency}", cancellationToken);
        }, cancellationToken);

    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default)
        => RunLockedAsync(async () =>
        {
            var acc = await RequireAsync(accountId, cancellationToken);
            acc.Release(amount);
            await _accounts.UpdateAsync(acc, cancellationToken);
            await _audit.LogAsync(acc.OwnerId, "ACCOUNT_RELEASE", "Account", acc.Id.ToString(),
                $"{Fmt(amount)} {acc.Currency}", cancellationToken);
        }, cancellationToken);

    public Task DebitAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
        => DebitAsync(accountId, [new LedgerLine(amount, LedgerEntryType.Withdrawal, description)], null, cancellationToken);

    public async Task DebitAsync(Guid accountId, IReadOnlyList<LedgerLine> lines, Guid? reference = null,
        CancellationToken cancellationToken = default)
    {
        ValidateLines(lines);

        await RunLockedAsync(async () =>
        {
            var acc = await RequireAsync(accountId, cancellationToken);
            RejectGroupAccount(acc);
            acc.Debit(lines.Sum(l => l.Amount));

            foreach (var line in lines)
            {
                await _ledger.AddAsync(new Transaction(acc.Id, ToTransactionType(line.Type), -line.Amount, acc.Currency,
                    line.Description, _clock, reference: reference), cancellationToken);
            }

            await _accounts.UpdateAsync(acc, cancellationToken);

            foreach (var line in lines)
            {
                await _audit.LogAsync(acc.OwnerId, "ACCOUNT_DEBIT", "Account", acc.Id.ToString(),
                    Details(line, acc.Currency, reference), cancellationToken);
            }
        }, cancellationToken);
    }

    public Task CreditAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
        => RunLockedAsync(async () =>
        {
            var acc = await RequireAsync(accountId, cancellationToken);
            acc.Credit(amount);
            await _ledger.AddAsync(new Transaction(acc.Id, TransactionType.Deposit, amount, acc.Currency, description, _clock), cancellationToken);
            await _accounts.UpdateAsync(acc, cancellationToken);
            await _audit.LogAsync(acc.OwnerId, "ACCOUNT_CREDIT", "Account", acc.Id.ToString(),
                $"{Fmt(amount)} {acc.Currency}: {description}", cancellationToken);
        }, cancellationToken);

    public async Task<Guid> TransferAsync(Guid fromAccountId, string toIban, decimal amount, string currency,
        string totpCode, CancellationToken cancellationToken = default)
    {
        var transferId = Guid.NewGuid();

        await RunLockedAsync(async () =>
        {
            var from = await _accounts.GetByIdAsync(fromAccountId, cancellationToken)
                ?? throw new TransferException(TransferFailure.NotFound, $"Account {fromAccountId} was not found.");

            if (from.Type == AccountType.Group)
            {
                throw new TransferException(TransferFailure.Forbidden, "Money leaves a group account only through an approved withdrawal.");
            }

            var ctx = new TransferContext(from, toIban, amount, currency, totpCode, transferId);
            await _pipeline.RunAsync(ctx, cancellationToken);
        }, cancellationToken);

        return transferId;
    }

    public async Task<AccountSummary> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default)
        => (await _management.CreateAsync(ownerId, currency, AccountType.Group, cancellationToken)).ToSummary();

    public async Task<Guid> TransferReservedAsync(Guid fromAccountId, string toIban, decimal amount, Guid reference,
        CancellationToken cancellationToken = default)
    {
        await RunLockedAsync(async () =>
        {
            if (await _ledger.HasReferenceAsync(fromAccountId, reference, cancellationToken))
            {
                return;
            }

            var from = await _accounts.GetByIdAsync(fromAccountId, cancellationToken)
                ?? throw new TransferException(TransferFailure.NotFound, $"Account {fromAccountId} was not found.");

            var ctx = new TransferContext(from, toIban, amount, from.Currency, string.Empty, reference) { FromReserved = true };
            await _pipeline.RunReservedPayoutAsync(ctx, cancellationToken);
        }, cancellationToken);

        return reference;
    }

    public async Task<IReadOnlyList<AccountSummary>> GetAccountsAsync(Guid userId, CancellationToken cancellationToken = default)
        => [.. (await _accounts.ListByOwnerAsync(userId, cancellationToken)).Select(a => a.ToSummary())];

    // Group (vault) accounts are spent only by TransferReservedAsync, after the vault's signers approved.
    private static void RejectGroupAccount(IndividualAccount account)
    {
        if (account.Type == AccountType.Group)
        {
            throw new GroupAccountDebitException(account.Id);
        }
    }

    private async Task<IndividualAccount> RequireAsync(Guid id, CancellationToken ct)
        => await _accounts.GetByIdAsync(id, ct) ?? throw new AccountNotFoundException(id);

    private static async Task RunLockedAsync(Func<Task> work, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);

        try
        {
            await work();
        }
        finally
        {
            Gate.Release();
        }
    }

    private static void ValidateLines(IReadOnlyList<LedgerLine> lines)
    {
        if (lines.Count == 0)
        {
            throw new ArgumentException("At least one ledger line is required.", nameof(lines));
        }

        foreach (var line in lines)
        {
            if (line.Amount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), "Amount must be positive.");
            }

            if (decimal.Round(line.Amount, 2) != line.Amount)
            {
                throw new ArgumentException("Amount cannot have more than 2 decimal places.", nameof(lines));
            }

            // Reject unknown types before any money moves.
            _ = ToTransactionType(line.Type);
        }
    }

    private static TransactionType ToTransactionType(LedgerEntryType type) => type switch
    {
        LedgerEntryType.Deposit => TransactionType.Deposit,
        LedgerEntryType.Withdrawal => TransactionType.Withdrawal,
        LedgerEntryType.CardPayment => TransactionType.CardPayment,
        LedgerEntryType.Transfer => TransactionType.Transfer,
        LedgerEntryType.RoundUp => TransactionType.RoundUp,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown ledger entry type.")
    };

    private static string Details(LedgerLine line, string currency, Guid? reference)
        => reference is null
            ? $"{Fmt(line.Amount)} {currency}: {line.Description}"
            : $"{Fmt(line.Amount)} {currency}: {line.Description} (ref {reference})";

    private static string Fmt(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
