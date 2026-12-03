using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Tests.Application;

public sealed class RegistrationValidatorTests
{
    private static IReadOnlyDictionary<string, string[]> ErrorsFor(RegisterRequest request) =>
        Assert.Throws<IdentityValidationException>(() => RegistrationValidator.Validate(request)).Errors;

    [Fact]
    public void Validate_LocalCitizen_NormalizesAndKeepsThePersonalCode()
    {
        var request = TestSupport.Local(email: "  Jonas@Example.COM ");

        var data = RegistrationValidator.Validate(request);

        Assert.Equal(LegalType.Local, data.LegalType);
        Assert.Equal("jonas@example.com", data.Email);
        Assert.Equal(TestSupport.ValidPersonalCode, data.PersonalCode);
        Assert.Equal(DocumentType.IdCard, data.DocumentType);
        Assert.IsType<LocalRegistrationDetails>(data.Details);
    }

    [Fact]
    public void Validate_ForeignStudent_KeepsTheTrackDetails()
    {
        var data = RegistrationValidator.Validate(TestSupport.Foreign());

        var details = Assert.IsType<ForeignRegistrationDetails>(data.Details);
        Assert.Equal("ES", details.Nationality);
        Assert.Equal(ResidentStatus.ErasmusStudent, details.Status);
        Assert.Equal("Vilnius University (MIF)", details.University);
        Assert.Null(data.PersonalCode);
    }

    [Fact]
    public void Validate_Business_KeepsTheRepresentativeCodeAndCompany()
    {
        var data = RegistrationValidator.Validate(TestSupport.Business());

        var details = Assert.IsType<BusinessRegistrationDetails>(data.Details);
        Assert.Equal("305891234", details.RegistrationCode);
        Assert.Equal("LT100014234511", details.VatNumber);
        Assert.Equal(TestSupport.ValidRepresentativeCode, data.PersonalCode);
    }

    [Fact]
    public void Validate_EmptyRequest_ReportsLegalTypeAndEveryCommonField()
    {
        var errors = ErrorsFor(new RegisterRequest());

        Assert.Equal(["fullName", "email", "password", "country", "kyc", "legalType"], errors.Keys);
    }

    [Fact]
    public void Validate_BadCommonFields_ReportsEachOne()
    {
        var request = TestSupport.Local();
        request = new RegisterRequest
        {
            LegalType = request.LegalType,
            FullName = "J",
            Email = "not-an-email",
            Password = "onlyletters",
            Country = "LTU",
            Phone = new string('1', 31),
            Address = new string('a', 201),
            Kyc = new KycDocumentRequest { DocumentNumber = "X1", Consent = false },
            Local = request.Local,
        };

        var errors = ErrorsFor(request);

        Assert.Equal(["fullName", "email", "password", "country", "phone", "address", "kyc.documentType", "kyc.consent", "kyc.documentNumber"],
            errors.Keys);
    }

    [Theory]
    [InlineData("secret1")] // 7 characters
    [InlineData("12345678")] // no letter
    [InlineData("abcdefgh")] // no digit
    public void Validate_WeakPassword_IsRejected(string password)
    {
        var local = TestSupport.Local();
        var request = new RegisterRequest
        {
            LegalType = local.LegalType, FullName = local.FullName, Email = local.Email, Password = password,
            Country = local.Country, Kyc = local.Kyc, Local = local.Local,
        };

        Assert.Contains("password", ErrorsFor(request).Keys);
    }

    [Fact]
    public void Validate_LocalWithInvalidPersonalCodeAndWrongDocument_ReportsBoth()
    {
        var local = TestSupport.Local(personalCode: "39405120000");
        var request = new RegisterRequest
        {
            LegalType = local.LegalType, FullName = local.FullName, Email = local.Email, Password = local.Password,
            Country = local.Country, Local = local.Local,
            Kyc = new KycDocumentRequest { DocumentType = DocumentType.RegistryExtract, DocumentNumber = "AB1234", Consent = true },
        };

        var errors = ErrorsFor(request);

        Assert.Equal(["local.personalCode", "kyc.documentType"], errors.Keys);
    }

    [Fact]
    public void Validate_TrackDetailsMissing_IsReported()
    {
        Assert.Contains("local", ErrorsFor(Without(TestSupport.Local())).Keys);
        Assert.Contains("foreign", ErrorsFor(Without(TestSupport.Foreign())).Keys);
        Assert.Contains("business", ErrorsFor(Without(TestSupport.Business())).Keys);
    }

    [Fact]
    public void Validate_DetailsForAnotherTrack_AreRejected()
    {
        var local = TestSupport.Local();
        var request = new RegisterRequest
        {
            LegalType = local.LegalType, FullName = local.FullName, Email = local.Email, Password = local.Password,
            Country = local.Country, Kyc = local.Kyc, Local = local.Local,
            Foreign = TestSupport.Foreign().Foreign, Business = TestSupport.Business().Business,
        };

        Assert.Equal(["foreign", "business"], ErrorsFor(request).Keys);

        var foreign = TestSupport.Foreign();
        var foreignWithLocal = new RegisterRequest
        {
            LegalType = foreign.LegalType, FullName = foreign.FullName, Email = foreign.Email, Password = foreign.Password,
            Country = foreign.Country, Kyc = foreign.Kyc, Foreign = foreign.Foreign, Local = local.Local,
        };

        Assert.Equal(["local"], ErrorsFor(foreignWithLocal).Keys);
    }

    [Fact]
    public void Validate_ForeignStudentWithoutUniversityOrStatus_IsRejected()
    {
        var student = WithForeign(new ForeignDetails { Nationality = "ES", Status = ResidentStatus.ErasmusStudent, TaxCountry = "ES" });
        Assert.Equal(["foreign.university"], ErrorsFor(student).Keys);

        var noStatus = WithForeign(new ForeignDetails { Nationality = "E", TaxCountry = "ES" });
        Assert.Equal(["foreign.nationality", "foreign.status"], ErrorsFor(noStatus).Keys);
    }

    [Fact]
    public void Validate_ForeignResident_DoesNotNeedAUniversity()
    {
        var resident = WithForeign(new ForeignDetails { Nationality = "es", Status = ResidentStatus.Resident, TaxCountry = "lt" });

        var details = Assert.IsType<ForeignRegistrationDetails>(RegistrationValidator.Validate(resident).Details);

        Assert.Null(details.University);
        Assert.Equal("LT", details.TaxCountry);
    }

    [Fact]
    public void Validate_BadCompanyFields_AreReported()
    {
        var business = TestSupport.Business();
        var request = new RegisterRequest
        {
            LegalType = business.LegalType, FullName = business.FullName, Email = business.Email, Password = business.Password,
            Country = business.Country, Kyc = business.Kyc,
            Business = new BusinessDetails
            {
                CompanyName = "",
                RegistrationCode = "12345",
                VatNumber = "DE123",
                IndustryCode = "62.01.01.01.1",
                RepresentativePersonalCode = "123",
            },
        };

        Assert.Equal(["business.companyName", "business.registrationCode", "business.vatNumber", "business.industryCode",
            "business.representativePersonalCode"], ErrorsFor(request).Keys);
    }

    [Fact]
    public void Validate_BusinessWithoutVatNumber_IsAccepted()
    {
        var business = TestSupport.Business();
        var request = new RegisterRequest
        {
            LegalType = business.LegalType, FullName = business.FullName, Email = business.Email, Password = business.Password,
            Country = business.Country, Kyc = business.Kyc,
            Business = new BusinessDetails { CompanyName = "UAB Test", RegistrationCode = "305891234", VatNumber = " ",
                RepresentativePersonalCode = TestSupport.ValidRepresentativeCode },
        };

        var details = Assert.IsType<BusinessRegistrationDetails>(RegistrationValidator.Validate(request).Details);

        Assert.Null(details.VatNumber);
        Assert.Null(details.IndustryCode);
    }

    private static RegisterRequest Without(RegisterRequest r) => new()
    {
        LegalType = r.LegalType, FullName = r.FullName, Email = r.Email, Password = r.Password, Country = r.Country, Kyc = r.Kyc,
    };

    private static RegisterRequest WithForeign(ForeignDetails details)
    {
        var f = TestSupport.Foreign();
        return new RegisterRequest
        {
            LegalType = f.LegalType, FullName = f.FullName, Email = f.Email, Password = f.Password, Country = f.Country, Kyc = f.Kyc,
            Foreign = details,
        };
    }
}
