namespace EuroGlobe.Vaults.Domain;

// The API maps each type to an HTTP status and returns Code in the problem response (ADR-M018).
public abstract class VaultException(string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
}

// 400
public sealed class VaultValidationException(IReadOnlyDictionary<string, string[]> errors)
    : VaultException(VaultErrorCodes.ValidationFailed, "One or more fields are invalid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;

    public static VaultValidationException For(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}

// 401
public sealed class VaultUnauthenticatedException()
    : VaultException(VaultErrorCodes.Unauthenticated, "You must be signed in.");

// 403: a member who may not do this.
public sealed class VaultForbiddenException(string code, string message)
    : VaultException(code, message);

// 404: also used for vaults the caller isn't in, so their existence isn't revealed.
public sealed class VaultNotFoundException(string code, string message)
    : VaultException(code, message)
{
    public static VaultNotFoundException Vault(Guid vaultId) =>
        new(VaultErrorCodes.VaultNotFound, $"Vault {vaultId} was not found.");

    public static VaultNotFoundException Withdrawal(Guid withdrawalId) =>
        new(VaultErrorCodes.WithdrawalNotFound, $"Withdrawal request {withdrawalId} was not found.");
}

// 409: not allowed in the current state, or a duplicate.
public sealed class VaultConflictException(string code, string message)
    : VaultException(code, message);

// 422: a business rule failed.
public sealed class VaultRuleViolationException(string code, string message, Exception? innerException = null)
    : VaultException(code, message, innerException);

public static class VaultErrorCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string Unauthenticated = "UNAUTHENTICATED";
    public const string NotVaultAdmin = "NOT_VAULT_ADMIN";
    public const string VaultNotFound = "VAULT_NOT_FOUND";
    public const string InvalidVaultState = "INVALID_VAULT_STATE";
    public const string AlreadyMember = "ALREADY_MEMBER";
    public const string InvitationNotOpen = "INVITATION_NOT_OPEN";
    public const string MaxMembersReached = "MAX_MEMBERS_REACHED";
    public const string NotEnoughMembers = "NOT_ENOUGH_MEMBERS";
    public const string ThresholdTooHigh = "THRESHOLD_TOO_HIGH";
    public const string VaultAccountUnavailable = "VAULT_ACCOUNT_UNAVAILABLE";
    public const string WithdrawalNotFound = "WITHDRAWAL_NOT_FOUND";
    public const string InvalidWithdrawalState = "INVALID_WITHDRAWAL_STATE";
    public const string AlreadyVoted = "ALREADY_VOTED";
    public const string WithdrawalExpired = "WITHDRAWAL_EXPIRED";
    public const string NotYetExpired = "NOT_YET_EXPIRED";
    public const string InvalidTotp = "INVALID_TOTP";
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
}
