namespace EuroGlobe.Identity.Domain;

/// <summary>
/// Base for every error the identity module reports to callers. The API maps each type to an HTTP status and
/// returns <see cref="Code"/> in the problem response (ADR-M018).
/// </summary>
public abstract class IdentityException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>400: the request itself is invalid.</summary>
public sealed class IdentityValidationException(IReadOnlyDictionary<string, string[]> errors)
    : IdentityException("VALIDATION_FAILED", "One or more fields are invalid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>401: no valid login token.</summary>
public sealed class IdentityUnauthenticatedException()
    : IdentityException("UNAUTHENTICATED", "You must be signed in.");

/// <summary>401: wrong email or password. Deliberately doesn't say which.</summary>
public sealed class InvalidCredentialsException()
    : IdentityException("INVALID_CREDENTIALS", "The email or password is incorrect.");

/// <summary>409: a user with this email already exists.</summary>
public sealed class EmailAlreadyRegisteredException()
    : IdentityException("EMAIL_TAKEN", "A user with this email is already registered.");

/// <summary>409: the 2FA setup can't be started or confirmed in its current state (e.g. already enabled).</summary>
public sealed class TwoFactorStateException(string code, string message) : IdentityException(code, message)
{
    public static TwoFactorStateException AlreadyEnabled() =>
        new("TWO_FACTOR_ALREADY_ENABLED", "Two-factor authentication is already set up.");

    public static TwoFactorStateException NotStarted() =>
        new("TWO_FACTOR_SETUP_NOT_STARTED", "Start the two-factor setup first.");
}

/// <summary>422: the code entered to confirm the 2FA setup is wrong, expired or already used.</summary>
public sealed class TwoFactorCodeRejectedException()
    : IdentityException("INVALID_TWO_FACTOR_CODE", "The code is wrong, expired or already used.");

/// <summary>401: login needs a 2FA code (none sent, or a wrong one).</summary>
public sealed class TwoFactorLoginException(string code, string message) : IdentityException(code, message)
{
    public static TwoFactorLoginException Required() =>
        new("TWO_FACTOR_REQUIRED", "Enter the 6-digit code from your authenticator app.");

    public static TwoFactorLoginException Invalid() =>
        new("INVALID_TWO_FACTOR_CODE", "The code is wrong, expired or already used.");
}
