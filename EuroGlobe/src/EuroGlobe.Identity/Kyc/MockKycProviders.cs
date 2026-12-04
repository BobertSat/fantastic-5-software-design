using Microsoft.Extensions.Options;

namespace EuroGlobe.Identity.Kyc;

// Mocks for the real KYC/AML providers and the State Registers (proposal: "auto-approve, with a configurable
// reject rule"). Each one approves everybody except what is listed under Identity:Kyc (ADR-S003).

internal sealed class MockDocumentVerifier(IOptions<IdentityModuleOptions> options) : IDocumentVerifier
{
    public Task<CheckResult> VerifyAsync(KycApplicant applicant, CancellationToken cancellationToken) =>
        Task.FromResult(Contains(options.Value.Kyc.RejectedDocumentNumbers, applicant.DocumentNumber)
            ? CheckResult.Fail("DOCUMENT_NOT_VERIFIED")
            : CheckResult.Pass);

    internal static bool Contains(IEnumerable<string> list, string value) =>
        list.Any(item => string.Equals(item.Trim(), value, StringComparison.OrdinalIgnoreCase));
}

internal sealed class MockAmlScreening(IOptions<IdentityModuleOptions> options) : IAmlScreening
{
    public Task<CheckResult> ScreenAsync(KycApplicant applicant, CancellationToken cancellationToken)
    {
        var kyc = options.Value.Kyc;
        if (MockDocumentVerifier.Contains(kyc.SanctionedNames, applicant.FullName))
        {
            return Task.FromResult(CheckResult.Fail("AML_SANCTIONS_MATCH"));
        }

        return Task.FromResult(MockDocumentVerifier.Contains(kyc.HighRiskCountries, applicant.Country)
            ? CheckResult.Fail("AML_HIGH_RISK_COUNTRY")
            : CheckResult.Pass);
    }
}

internal sealed class MockStateRegister(IOptions<IdentityModuleOptions> options) : IStateRegister
{
    public Task<CheckResult> CheckCompanyAsync(string registrationCode, string representativePersonalCode, CancellationToken cancellationToken) =>
        Task.FromResult(MockDocumentVerifier.Contains(options.Value.Kyc.UnknownCompanyCodes, registrationCode)
            ? CheckResult.Fail("COMPANY_NOT_IN_STATE_REGISTER")
            : CheckResult.Pass);
}
