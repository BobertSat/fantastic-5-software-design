using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Documents;

/// <summary>
/// The uploads each registration track needs before onboarding can finish (SCR-01A/B/C; ADR-S004). The web app's
/// document step (<c>OnboardingDocumentsPage</c>) shows the same rule; this is the copy the server enforces.
/// </summary>
public static class KycDocumentRequirements
{
    /// <summary>
    /// SCR-01A "Upload ID / Passport", SCR-01B "Passport Scan" (the Erasmus proof is optional) and SCR-01C
    /// "Certificate: registry_extract.pdf".
    /// </summary>
    public static IReadOnlyList<KycDocumentKind> RequiredFor(LegalType legalType) => legalType switch
    {
        LegalType.Local or LegalType.Foreign => [KycDocumentKind.IdentityDocument],
        LegalType.Business => [KycDocumentKind.RegistryExtract],
        _ => throw new ArgumentOutOfRangeException(nameof(legalType), legalType, "Unknown registration track."),
    };
}

/// <summary>422: a Pending user tried to finish onboarding before uploading the documents their track needs.</summary>
public sealed class KycDocumentsMissingException(IReadOnlyList<KycDocumentKind> missing)
    : IdentityException("KYC_DOCUMENTS_MISSING", $"Upload the required documents first: {string.Join(", ", missing)}.")
{
    public IReadOnlyList<KycDocumentKind> Missing { get; } = missing;
}
