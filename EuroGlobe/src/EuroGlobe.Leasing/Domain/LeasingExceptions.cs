namespace EuroGlobe.Leasing.Domain;

// Code is a stable, machine-readable value the API returns, so clients don't have to parse messages.
public abstract class LeasingException(string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
}

public sealed class InvalidLeasingStateException(LeasingState state, string action)
    : LeasingException("INVALID_LEASING_STATE", $"Cannot {action}: the leasing contract is {state}.")
{
    public LeasingState State { get; } = state;

    public string Action { get; } = action;
}

public sealed class LeasingValidationException(IReadOnlyDictionary<string, string[]> errors)
    : LeasingException("LEASING_VALIDATION", "The leasing contract is not valid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

public sealed class LeasingUnauthenticatedException()
    : LeasingException("UNAUTHENTICATED", "You must be signed in.");

public sealed class InvalidTotpException()
    : LeasingException("INVALID_TOTP", "The confirmation code is not valid.");

public sealed class LeasingNotFoundException : LeasingException
{
    private LeasingNotFoundException(string code, string message)
        : base(code, message)
    {
    }

    public static LeasingNotFoundException Contract(Guid id) => new("LEASING_NOT_FOUND", $"Leasing contract {id} was not found.");

    public static LeasingNotFoundException Vehicle(Guid id) => new("VEHICLE_NOT_FOUND", $"Vehicle {id} was not found.");
}

// A well-formed request that the leasing rules refuse.
public sealed class LeasingRuleViolationException(string code, string message, Exception? innerException = null)
    : LeasingException(code, message, innerException)
{
    public const string KycIncomplete = "KYC_INCOMPLETE";
    public const string AccountNotOwned = "ACCOUNT_NOT_OWNED";
    public const string AccountCurrency = "ACCOUNT_CURRENCY";
    public const string AccountNotEligible = "ACCOUNT_NOT_ELIGIBLE";
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
    public const string AccountNotActive = "ACCOUNT_NOT_ACTIVE";
    public const string PaymentFailed = "PAYMENT_FAILED";
}
