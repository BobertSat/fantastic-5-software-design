namespace EuroGlobe.Investments.Application;

// Every error the investments API returns on purpose, with a machine-readable code (ADR-I007).
public class InvestmentException(string code, string message) : Exception(message)
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string KycNotVerified = "KYC_NOT_VERIFIED";

    public string Code { get; } = code;
}

// 400: the request is wrong. Field names the JSON property.
public sealed class InvestmentValidationException(string field, string message)
    : InvestmentException(ValidationFailed, message)
{
    public string Field { get; } = field;
}

// 422: the request is fine, but the user can't do this yet.
public sealed class InvestmentRuleException(string code, string message) : InvestmentException(code, message);
