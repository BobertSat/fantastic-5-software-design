using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Kyc;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Identity.Tests.Kyc;

public sealed class KycFacadeTests
{
    private static readonly KycApplicant LocalApplicant =
        new(LegalType.Local, "Jonas Kazlauskas", "LT", DocumentType.IdCard, "AB123456", TestSupport.ValidPersonalCode, null);

    private static readonly KycApplicant BusinessApplicant =
        new(LegalType.Business, "Viktoras Navickas", "LT", DocumentType.RegistryExtract, "RC-1", TestSupport.ValidRepresentativeCode, "305891234");

    private static async Task<KycDecision> CheckAsync(KycApplicant applicant, params (string Key, string? Value)[] settings)
    {
        await using var provider = TestSupport.BuildModule(settings);
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<KycFacade>().CheckAsync(applicant, CancellationToken.None);
    }

    [Fact]
    public async Task Check_NoRejectRulesConfigured_ApprovesEveryTrack()
    {
        Assert.True((await CheckAsync(LocalApplicant)).Passed);
        Assert.Empty((await CheckAsync(BusinessApplicant)).RejectionReasons);
    }

    [Fact]
    public async Task Check_ListedDocumentNumber_FailsDocumentVerification()
    {
        var decision = await CheckAsync(LocalApplicant, ("Identity:Kyc:RejectedDocumentNumbers:0", " ab123456 "));

        Assert.False(decision.Passed);
        Assert.Equal(["DOCUMENT_NOT_VERIFIED"], decision.RejectionReasons);
    }

    [Fact]
    public async Task Check_SanctionedNameOrHighRiskCountry_FailsAml()
    {
        Assert.Equal(["AML_SANCTIONS_MATCH"],
            (await CheckAsync(LocalApplicant, ("Identity:Kyc:SanctionedNames:0", "jonas kazlauskas"))).RejectionReasons);
        Assert.Equal(["AML_HIGH_RISK_COUNTRY"],
            (await CheckAsync(LocalApplicant, ("Identity:Kyc:HighRiskCountries:0", "LT"))).RejectionReasons);
    }

    [Fact]
    public async Task Check_UnknownCompany_FailsStateRegistersOnlyForBusiness()
    {
        var unknownCompany = ("Identity:Kyc:UnknownCompanyCodes:0", (string?)"305891234");

        Assert.Equal(["COMPANY_NOT_IN_STATE_REGISTER"], (await CheckAsync(BusinessApplicant, unknownCompany)).RejectionReasons);
        Assert.True((await CheckAsync(LocalApplicant, unknownCompany)).Passed);
    }

    [Fact]
    public async Task Check_SeveralFailures_ReportsAllReasons()
    {
        var decision = await CheckAsync(BusinessApplicant,
            ("Identity:Kyc:RejectedDocumentNumbers:0", "RC-1"),
            ("Identity:Kyc:SanctionedNames:0", "Viktoras Navickas"),
            ("Identity:Kyc:UnknownCompanyCodes:0", "305891234"));

        Assert.Equal(["DOCUMENT_NOT_VERIFIED", "AML_SANCTIONS_MATCH", "COMPANY_NOT_IN_STATE_REGISTER"], decision.RejectionReasons);
    }
}
