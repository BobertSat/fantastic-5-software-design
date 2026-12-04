namespace EuroGlobe.Identity.Documents;

/// <summary>What the file proves (SCR-01A/B/C upload fields).</summary>
public enum KycDocumentKind
{
    /// <summary>SCR-01A "Upload ID / Passport", SCR-01B "Passport Scan".</summary>
    IdentityDocument,

    /// <summary>SCR-01B "Erasmus Proof" (learning agreement or university certificate).</summary>
    StudentCertificate,

    /// <summary>SCR-01C "Certificate: registry_extract.pdf".</summary>
    RegistryExtract,

    ProofOfAddress,
}

/// <summary>
/// An uploaded KYC file (table <c>identity.kyc_documents</c>). Our proposal: "No document upload processing, only file
/// storage." The bytes are stored AES-256 encrypted in the database (ADR-S007).
/// </summary>
internal sealed class KycDocument
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public KycDocumentKind Kind { get; set; }

    /// <summary>The uploaded name without any path, for showing and downloading.</summary>
    public string FileName { get; set; } = "";

    /// <summary>Detected from the file's first bytes, not taken from the client.</summary>
    public string ContentType { get; set; } = "";

    public long SizeBytes { get; set; }

    /// <summary>SHA-256 of the original file, so a stored file can be matched to a copy.</summary>
    public string Sha256 { get; set; } = "";

    public DateTimeOffset UploadedAt { get; set; }

    /// <summary>Encrypted file bytes.</summary>
    public byte[] Content { get; set; } = [];
}
