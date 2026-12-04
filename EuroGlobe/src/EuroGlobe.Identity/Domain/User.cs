namespace EuroGlobe.Identity.Domain;

/// <summary>
/// A customer (table <c>identity.users</c>). Merges <c>euroglobe.sql</c> <c>users</c> (email, password hash)
/// with Fig. 15 <c>User</c> (legal type, KYC status, personal code); see ADR-S003.
/// </summary>
internal sealed class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Stored lower-case and trimmed, so login is case-insensitive. Unique.</summary>
    public string Email { get; set; } = "";

    public string PasswordHash { get; set; } = "";

    /// <summary>The person's name; for a business, the legal representative's name.</summary>
    public string FullName { get; set; } = "";

    public LegalType LegalType { get; set; }

    public KycStatus KycStatus { get; set; } = KycStatus.Pending;

    /// <summary>
    /// Lithuanian personal code: the customer's own (local) or the legal representative's (business).
    /// Stored AES-256 encrypted (ADR-S007).
    /// </summary>
    public string? PersonalCode { get; set; }

    /// <summary>ISO 3166-1 alpha-2 country of residence.</summary>
    public string Country { get; set; } = "";

    public string? Phone { get; set; }

    public string? Address { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Base32 TOTP secret (RFC 6238), set when the 2FA setup starts (SCR-02). Table 8.1: <c>User.two_factor_secret</c>.
    /// Stored AES-256 encrypted (ADR-S007).
    /// </summary>
    public string? TwoFactorSecret { get; set; }

    /// <summary>True once the user has confirmed the setup with a correct code.</summary>
    public bool TwoFactorEnabled { get; set; }

    /// <summary>The 30-second time step of the last accepted code, so a code can't be used twice (ADR-S004).</summary>
    public long? TwoFactorLastUsedStep { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>): two requests can't both use the same code.</summary>
    public uint Version { get; set; }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}

/// <summary>
/// The outcome of the automated KYC/AML checks at registration (table <c>identity.kyc_records</c>; spec §11.1
/// names the entity <c>KycRecord</c>). One row per check run.
/// </summary>
internal sealed class KycRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public DocumentType DocumentType { get; set; }

    /// <summary>Stored AES-256 encrypted (ADR-S007).</summary>
    public string DocumentNumber { get; set; } = "";

    /// <summary>The track-specific registration details (SCR-01A/B/C) as JSON.</summary>
    public string Details { get; set; } = "{}";

    public bool Passed { get; set; }

    public List<string> RejectionReasons { get; set; } = [];

    public DateTimeOffset ConsentGivenAt { get; set; }

    public DateTimeOffset CheckedAt { get; set; }
}
