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
