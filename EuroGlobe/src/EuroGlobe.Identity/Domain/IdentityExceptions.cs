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
