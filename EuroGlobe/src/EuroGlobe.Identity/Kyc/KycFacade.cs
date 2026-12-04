using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Kyc;

/// <summary>Everything the external checks need to know about an applicant.</summary>
internal sealed record KycApplicant(
    LegalType LegalType,
    string FullName,
    string Country,
    DocumentType DocumentType,
    string DocumentNumber,
    string? PersonalCode,
    string? CompanyRegistrationCode);

/// <summary>One external check's answer. <see cref="Reason"/> is set only when it failed.</summary>
internal sealed record CheckResult(bool Passed, string? Reason = null)
{
    public static readonly CheckResult Pass = new(true);

    public static CheckResult Fail(string reason) => new(false, reason);
}

internal sealed record KycDecision(bool Passed, IReadOnlyList<string> RejectionReasons);

/// <summary>Identity document verification provider (ID card / passport / registry extract).</summary>
internal interface IDocumentVerifier
{
    Task<CheckResult> VerifyAsync(KycApplicant applicant, CancellationToken cancellationToken);
}

/// <summary>Anti-money-laundering screening (sanctions and PEP lists).</summary>
internal interface IAmlScreening
{
    Task<CheckResult> ScreenAsync(KycApplicant applicant, CancellationToken cancellationToken);
}

/// <summary>Lithuanian State Registers (Registrų centras): does the company exist, and is this its representative?</summary>
internal interface IStateRegister
{
    Task<CheckResult> CheckCompanyAsync(string registrationCode, string representativePersonalCode, CancellationToken cancellationToken);
}

/// <summary>
/// Facade pattern (spec §11.1 "Registration and KYC: Facade"): one call runs every check the applicant's track
/// needs and hides the individual providers from the registration flow (ADR-S003).
/// </summary>
internal sealed class KycFacade(IDocumentVerifier documents, IAmlScreening aml, IStateRegister stateRegister)
{
    public async Task<KycDecision> CheckAsync(KycApplicant applicant, CancellationToken cancellationToken)
    {
        var results = new List<CheckResult>
        {
            await documents.VerifyAsync(applicant, cancellationToken),
            await aml.ScreenAsync(applicant, cancellationToken),
        };

        // Table 8.1, SCR-01C: "Queries State Registers database for legal representative".
        if (applicant.LegalType == LegalType.Business)
        {
            results.Add(await stateRegister.CheckCompanyAsync(applicant.CompanyRegistrationCode!, applicant.PersonalCode!, cancellationToken));
        }

        var reasons = results.Where(r => !r.Passed).Select(r => r.Reason!).ToList();
        return new KycDecision(reasons.Count == 0, reasons);
    }
}
