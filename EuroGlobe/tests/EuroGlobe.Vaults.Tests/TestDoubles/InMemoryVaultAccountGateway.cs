using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Tests.TestDoubles;

// Vault accounts in memory, with the accounts module's rules, for tests that don't need the real module.
internal sealed class InMemoryVaultAccountGateway : IVaultAccountGateway
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Account> _accounts = [];
    private readonly List<VaultPayout> _payouts = [];

    public IReadOnlyList<VaultPayout> Payouts
    {
        get { lock (_lock) { return [.. _payouts]; } }
    }

    public Task<VaultAccount> OpenGroupAccountAsync(Guid ownerId, string currency, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            string iban;
            do
            {
                iban = Iban.Generate();
            }
            while (_accounts.Values.Any(a => a.Iban == iban));

            var account = new Account(Guid.CreateVersion7(), iban);
            _accounts[account.Id] = account;
            return Task.FromResult(new VaultAccount(account.Id, iban));
        }
    }

    public Guid AccountIdOf(string iban)
    {
        lock (_lock)
        {
            return _accounts.Values.Single(a => a.Iban == iban).Id;
        }
    }

    public Task<decimal> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        Read(accountId, a => a.Balance);

    public Task<decimal> GetAvailableBalanceAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        Read(accountId, a => a.Balance - a.Reserved);

    public Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) =>
        Change(accountId, amount, a =>
        {
            if (amount > a.Balance - a.Reserved)
            {
                throw new VaultAccountException(VaultAccountException.InsufficientFunds,
                    FormattableString.Invariant($"Insufficient funds: requested {amount:0.00}, available {a.Balance - a.Reserved:0.00}."));
            }

            a.Reserved += amount;
        });

    public Task ReleaseAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) =>
        Change(accountId, amount, a =>
        {
            if (amount > a.Reserved)
            {
                throw new VaultAccountException(VaultAccountException.InvalidAmount, "Cannot release more than is reserved.");
            }

            a.Reserved -= amount;
        });

    public Task TransferReservedAsync(Guid accountId, string toIban, decimal amount, Guid reference, CancellationToken cancellationToken = default) =>
        Change(accountId, amount, a =>
        {
            if (amount > a.Reserved)
            {
                throw new VaultAccountException(VaultAccountException.InsufficientFunds, "Cannot pay out more than is reserved.");
            }

            a.Reserved -= amount;
            a.Balance -= amount;
            _payouts.Add(new VaultPayout(accountId, toIban, amount, reference));
        });

    public Task DepositAsync(Guid accountId, decimal amount, CancellationToken cancellationToken = default) =>
        Change(accountId, amount, a => a.Balance += amount);

    private Task<decimal> Read(Guid accountId, Func<Account, decimal> read)
    {
        lock (_lock)
        {
            return Task.FromResult(read(Find(accountId)));
        }
    }

    private Task Change(Guid accountId, decimal amount, Action<Account> change)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw new VaultAccountException(VaultAccountException.InvalidAmount, "Amount must be positive with at most 2 decimal places.");
        }

        lock (_lock)
        {
            change(Find(accountId));
        }

        return Task.CompletedTask;
    }

    private Account Find(Guid accountId) =>
        _accounts.TryGetValue(accountId, out var account)
            ? account
            : throw new VaultAccountException(VaultAccountException.AccountNotFound, $"Vault account {accountId} was not found.");

    private sealed class Account(Guid id, string iban)
    {
        public Guid Id { get; } = id;

        public string Iban { get; } = iban;

        public decimal Balance { get; set; }

        public decimal Reserved { get; set; }
    }
}

internal sealed record VaultPayout(Guid AccountId, string ToIban, decimal Amount, Guid Reference);
