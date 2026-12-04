using EuroGlobe.Accounts.Domain;
using EuroGlobe.Accounts.Repositories;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;

namespace EuroGlobe.Accounts.Services;

public interface IAccountManagementService
{
    Task<IndividualAccount> CreateAsync(Guid userId, string currency, AccountType type = AccountType.Individual, CancellationToken cancellationToken = default);
    Task<IndividualAccount?> GetAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<IndividualAccount>> ListByUserAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed record CurrencyBalance(string Currency, decimal Balance);

public sealed class AccountManagementService(IAccountRepository accounts, IAuditLog audit, IClock clock) : IAccountManagementService
{
    public static readonly IReadOnlySet<string> SupportedCurrencies = new HashSet<string> { "EUR", "USD", "GBP" };

    private readonly IAccountRepository _accounts = accounts;
    private readonly IAuditLog _audit = audit;
    private readonly IClock _clock = clock;

    public async Task<IndividualAccount> CreateAsync(Guid userId, string currency, AccountType type = AccountType.Individual,
        CancellationToken cancellationToken = default)
    {
        currency = currency.Trim().ToUpperInvariant();
        if (!SupportedCurrencies.Contains(currency))
        {
            throw new AccountValidationException($"Currency '{currency}' is not supported. Supported: {string.Join(", ", SupportedCurrencies)}.");
        }

        string iban;
        do
        {
            iban = IbanGenerator.Generate();
        }
        while (await _accounts.GetByIbanAsync(iban, cancellationToken) is not null);

        var account = new IndividualAccount(userId, iban, currency, _clock, type);
        await _accounts.AddAsync(account, cancellationToken);
        await _audit.LogAsync(userId, "ACCOUNT_CREATED", "Account", account.Id.ToString(),
            $"{type} {account.Currency} {account.Iban}", cancellationToken);
        return account;
    }

    public Task<IndividualAccount?> GetAsync(Guid accountId, CancellationToken ct = default)
        => _accounts.GetByIdAsync(accountId, ct);

    public Task<IReadOnlyList<IndividualAccount>> ListByUserAsync(Guid userId, CancellationToken ct = default)
        => _accounts.ListByOwnerAsync(userId, ct);

    // Composite (spec §6.6): one GroupAccount per currency holds the user's accounts and sums them; no FX between currencies.
    public async Task<IReadOnlyList<CurrencyBalance>> GetBalancesByCurrencyAsync(Guid userId, CancellationToken ct = default)
    {
        var groups = new Dictionary<string, GroupAccount>();
        foreach (var account in await _accounts.ListByOwnerAsync(userId, ct))
        {
            if (!groups.TryGetValue(account.Currency, out var group))
            {
                groups[account.Currency] = group = new GroupAccount($"{account.Currency} total", account.Currency);
            }

            group.AddAccount(account);
        }

        return groups.Values.OrderBy(g => g.Currency).Select(g => new CurrencyBalance(g.Currency, g.CalculateBalance())).ToList();
    }
}