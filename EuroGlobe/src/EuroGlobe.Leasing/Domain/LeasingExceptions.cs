namespace EuroGlobe.Leasing.Domain;

/// <summary>
/// Base for every error the leasing module reports to callers. <see cref="Code"/> is a stable,
/// machine-readable value the API can return, so clients don't have to parse messages.
/// </summary>
public abstract class LeasingException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>The action is not allowed in the contract's current state (ADR-L001).</summary>
public sealed class InvalidLeasingStateException(LeasingState state, string action)
    : LeasingException("INVALID_LEASING_STATE", $"Cannot {action}: the leasing contract is {state}.")
{
    public LeasingState State { get; } = state;

    public string Action { get; } = action;
}
