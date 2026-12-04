using EuroGlobe.Contracts.Time;

namespace EuroGlobe.Accounts.Domain;

public enum TransactionType
{
    Deposit,
    Withdrawal,
    CardPayment,
    Transfer,
    RoundUp
}


public class Transaction
{
    public Transaction(Guid accountId, TransactionType type, decimal amount, string currency,
        string description, IClock clock, string? counterpartyIban = null, Guid? reference = null)
    {
        AccountId = accountId;
        Type = type;
        Amount = amount;
        Currency = currency;
        Description = description;
        CounterpartyIban = counterpartyIban;
        Reference = reference;
        CreatedAt = clock.UtcNow;
    }

    private Transaction() // EF Core
    {
        Currency = null!;
        Description = null!;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid AccountId { get; private set; }
    public TransactionType Type { get; private set; }
    public decimal Amount { get; private set; } // Ledger entry. Amount is signed: negative = money out, positive = money in
    public string Currency { get; private set; }
    public string Description { get; private set; }
    public string? CounterpartyIban { get; private set; }
    public Guid? Reference { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
