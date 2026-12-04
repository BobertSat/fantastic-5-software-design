namespace EuroGlobe.Contracts.Interfaces;

// Every error IAccountService throws on purpose. Other modules can read Code without referencing the Accounts module.
public class AccountOperationException(string code, string message) : Exception(message)
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string AccountNotFound = "ACCOUNT_NOT_FOUND";
    public const string AccountNotActive = "ACCOUNT_NOT_ACTIVE";
    public const string ConcurrentUpdate = "CONCURRENT_UPDATE";
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
    public const string KycNotVerified = "KYC_NOT_VERIFIED";
    public const string CurrencyMismatch = "CURRENCY_MISMATCH";
    public const string GroupAccountDebit = "GROUP_ACCOUNT_DEBIT";
    public const string TransferForbidden = "TRANSFER_FORBIDDEN";
    public const string TransferRejected = "TRANSFER_REJECTED";

    public string Code { get; } = code;
}
