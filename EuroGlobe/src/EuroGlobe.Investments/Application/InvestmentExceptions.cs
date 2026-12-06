namespace EuroGlobe.Investments.Application;

// Every error the investments API returns on purpose, with a machine-readable code (ADR-I007, ADR-I008, ADR-I010).
public abstract class InvestmentException(string code, string message) : Exception(message)
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string KycNotVerified = "KYC_NOT_VERIFIED";
    public const string InvalidTotp = "INVALID_TOTP";
    public const string AccountNotFound = "ACCOUNT_NOT_FOUND";
    public const string NoEurAccount = "NO_EUR_ACCOUNT";
    public const string PriceUnavailable = "PRICE_UNAVAILABLE";
    public const string InvestingFailed = "INVESTING_FAILED";
    public const string NothingToSell = "NOTHING_TO_SELL";
    public const string InsufficientUnits = "INSUFFICIENT_UNITS";
    public const string SaleTooSmall = "SALE_TOO_SMALL";
    public const string SellingFailed = "SELLING_FAILED";

    public string Code { get; } = code;
}

// 400: the request is wrong. Field names the JSON property.
public sealed class InvestmentValidationException(string field, string message)
    : InvestmentException(ValidationFailed, message)
{
    public string Field { get; } = field;
}

// 403: the 2FA confirmation code is wrong or already used.
public sealed class InvestmentForbiddenException(string code, string message) : InvestmentException(code, message);

// 404: the account doesn't exist or isn't the caller's.
public sealed class InvestmentNotFoundException(string code, string message) : InvestmentException(code, message);

// 422: the request is fine, but the user can't do this yet.
public sealed class InvestmentRuleException(string code, string message) : InvestmentException(code, message);

// 503: a dependency (prices, accounts, database) failed; nothing was bought and no money is kept.
public sealed class InvestmentUnavailableException(string code, string message) : InvestmentException(code, message);
