using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Application;

/// <summary>
/// <c>POST /api/users/register</c> (spec §9.3, SCR-01A/B/C). Nullable fields are nullable only so a missing
/// value is reported as a validation error. Exactly one of <see cref="Local"/>, <see cref="Foreign"/> and
/// <see cref="Business"/> must be sent, matching <see cref="LegalType"/> (ADR-S003).
/// </summary>
public sealed class RegisterRequest
{
    public LegalType? LegalType { get; init; }

    /// <summary>The person's name; for a business, the legal representative's name.</summary>
    public string? FullName { get; init; }

    public string? Email { get; init; }

    public string? Password { get; init; }

    /// <summary>ISO 3166-1 alpha-2 country of residence, e.g. <c>LT</c>.</summary>
    public string? Country { get; init; }

    public string? Phone { get; init; }

    public string? Address { get; init; }

    public KycDocumentRequest? Kyc { get; init; }

    public LocalDetails? Local { get; init; }

    public ForeignDetails? Foreign { get; init; }

    public BusinessDetails? Business { get; init; }
}

/// <summary>Spec §9.3 <c>kyc</c> block: the uploaded identity document and the SCR-01 consent checkbox.</summary>
public sealed class KycDocumentRequest
{
    public DocumentType? DocumentType { get; init; }

    public string? DocumentNumber { get; init; }

    /// <summary>"[X] Consent KYC/AML &amp; Terms of Service". Must be true.</summary>
    public bool Consent { get; init; }
}

/// <summary>SCR-01A: local citizen.</summary>
public sealed class LocalDetails
{
    public string? PersonalCode { get; init; }
}

/// <summary>SCR-01B: foreign resident or Erasmus student.</summary>
public sealed class ForeignDetails
{
    /// <summary>ISO 3166-1 alpha-2, e.g. <c>ES</c>.</summary>
    public string? Nationality { get; init; }

    public ResidentStatus? Status { get; init; }

    /// <summary>Required for Erasmus students.</summary>
    public string? University { get; init; }

    /// <summary>ISO 3166-1 alpha-2 tax residence.</summary>
    public string? TaxCountry { get; init; }
}

/// <summary>SCR-01C: commercial entity (SME).</summary>
public sealed class BusinessDetails
{
    public string? CompanyName { get; init; }

    /// <summary>Lithuanian company code, 9 digits. Checked against the State Registers.</summary>
    public string? RegistrationCode { get; init; }

    /// <summary>Optional, e.g. <c>LT100014234511</c>.</summary>
    public string? VatNumber { get; init; }

    /// <summary>Optional NACE code, e.g. <c>62.01</c>.</summary>
    public string? IndustryCode { get; init; }

    public string? RepresentativePersonalCode { get; init; }
}

/// <summary>Response of a registration. <see cref="KycStatus"/> is Pending or Rejected (ADR-S003).</summary>
public sealed class RegistrationResult
{
    public required Guid UserId { get; init; }

    public required KycStatus KycStatus { get; init; }

    public required IReadOnlyList<string> RejectionReasons { get; init; }
}

/// <summary><c>POST /api/auth/login</c> (spec §9.3).</summary>
public sealed class LoginRequest
{
    public string? Email { get; init; }

    public string? Password { get; init; }

    /// <summary>The 6-digit authenticator code. Required once 2FA is set up (ADR-S004).</summary>
    public string? TotpCode { get; init; }
}

/// <summary>Spec §9.3 login response, plus the expiry and KYC status (ADR-S002).</summary>
public sealed class LoginResult
{
    /// <summary>JWT to send as <c>Authorization: Bearer &lt;token&gt;</c>.</summary>
    public required string Token { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public required Guid UserId { get; init; }

    public required KycStatus KycStatus { get; init; }
}

/// <summary><c>GET /api/users/me</c>: the signed-in user's profile.</summary>
public sealed class UserProfile
{
    public required Guid Id { get; init; }

    public required string Email { get; init; }

    public required string FullName { get; init; }

    public required LegalType LegalType { get; init; }

    public required KycStatus KycStatus { get; init; }

    public required string Country { get; init; }

    public string? Phone { get; init; }

    public string? Address { get; init; }

    public required bool TwoFactorEnabled { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>SCR-02: what the authenticator app needs. The client draws <see cref="OtpAuthUri"/> as a QR code.</summary>
public sealed class TwoFactorSetup
{
    /// <summary>The secret in groups of four, for typing it into the app by hand.</summary>
    public required string SetupKey { get; init; }

    /// <summary><c>otpauth://totp/...</c> link to show as a QR code.</summary>
    public required string OtpAuthUri { get; init; }
}

/// <summary>SCR-02 "Verify &amp; Finish Onboarding": the first code from the app.</summary>
public sealed class ConfirmTwoFactorRequest
{
    public string? Code { get; init; }
}

public sealed class TwoFactorStatus
{
    public required bool TwoFactorEnabled { get; init; }

    public required KycStatus KycStatus { get; init; }
}
