namespace EuroGlobe.Contracts.Interfaces;

public sealed record AccountSummary(
    Guid Id,
    Guid OwnerId,
    string Iban,
    string Currency,
    string Type,
    decimal Balance,
    decimal AvailableBalance,
    string Status);

public enum LedgerEntryType
{
    Deposit,
    Withdrawal,
    CardPayment,
    Transfer,
    RoundUp
}

// Amount is always positive; the method called decides debit or credit.
public sealed record LedgerLine(decimal Amount, LedgerEntryType Type, string Description);
