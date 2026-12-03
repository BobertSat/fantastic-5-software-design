using System.Net.Mail;
using System.Text.RegularExpressions;
using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Application;

/// <summary>A registration that passed validation: required values are non-null and trimmed.</summary>
internal sealed record ValidRegistration(
    LegalType LegalType,
    string FullName,
    string Email,
    string Password,
    string Country,
    string? Phone,
    string? Address,
    DocumentType DocumentType,
    string DocumentNumber,
    string? PersonalCode,
    RegistrationDetails Details);

/// <summary>The track-specific part of a registration, stored as JSON in <c>kyc_records.details</c>.</summary>
internal abstract record RegistrationDetails;

/// <summary>SCR-01A. The personal code is a <see cref="User"/> column (Fig. 15), so nothing else is kept here.</summary>
internal sealed record LocalRegistrationDetails : RegistrationDetails;

internal sealed record ForeignRegistrationDetails(string Nationality, ResidentStatus Status, string? University, string TaxCountry)
    : RegistrationDetails;

internal sealed record BusinessRegistrationDetails(string CompanyName, string RegistrationCode, string? VatNumber, string? IndustryCode)
    : RegistrationDetails;

/// <summary>Field rules for <c>POST /api/users/register</c> (ADR-S003). Collects every error, then throws once.</summary>
internal static partial class RegistrationValidator
{
    internal const int MinPasswordLength = 8;

    private static readonly Dictionary<LegalType, DocumentType[]> AllowedDocuments = new()
    {
        [LegalType.Local] = [DocumentType.IdCard, DocumentType.Passport],
        [LegalType.Foreign] = [DocumentType.Passport, DocumentType.ResidencePermit],
        [LegalType.Business] = [DocumentType.RegistryExtract],
    };

    public static ValidRegistration Validate(RegisterRequest request)
    {
        var errors = new Errors();

        var fullName = Text(request.FullName, "fullName", 2, 200, errors);
        var email = Email(request.Email, errors);
        Password(request.Password, errors);
        var country = CountryCode(request.Country, "country", errors);
        var phone = Optional(request.Phone, "phone", 30, errors);
        var address = Optional(request.Address, "address", 200, errors);
        var documentNumber = Kyc(request, errors);

        if (request.LegalType is not { } legalType)
        {
            errors.Add("legalType", "Choose Local, Foreign or Business.");
            throw errors.ToException();
        }

        OnlyMatchingDetails(request, legalType, errors);
        var (personalCode, details) = legalType switch
        {
            LegalType.Local => LocalTrack(request.Local, errors),
            LegalType.Foreign => ForeignTrack(request.Foreign, errors),
            _ => BusinessTrack(request.Business, errors),
        };

        if (request.Kyc?.DocumentType is { } documentType && !AllowedDocuments[legalType].Contains(documentType))
        {
            errors.Add("kyc.documentType", $"A {legalType} registration needs one of: {string.Join(", ", AllowedDocuments[legalType])}.");
        }

        if (errors.Any)
        {
            throw errors.ToException();
        }

        return new ValidRegistration(legalType, fullName!, email!, request.Password!, country!, phone, address,
            request.Kyc!.DocumentType!.Value, documentNumber!, personalCode, details!);
    }

    private static string? Kyc(RegisterRequest request, Errors errors)
    {
        if (request.Kyc is not { } kyc)
        {
            errors.Add("kyc", "The identity document and consent are required.");
            return null;
        }

        if (kyc.DocumentType is null)
        {
            errors.Add("kyc.documentType", "The document type is required.");
        }

        if (!kyc.Consent)
        {
            errors.Add("kyc.consent", "You must consent to the KYC/AML checks and the Terms of Service.");
        }

        var number = kyc.DocumentNumber?.Trim().ToUpperInvariant();
        if (number is null || !DocumentNumberPattern().IsMatch(number))
        {
            errors.Add("kyc.documentNumber", "Use 3-50 letters, digits or dashes.");
            return null;
        }

        return number;
    }

    private static void OnlyMatchingDetails(RegisterRequest request, LegalType legalType, Errors errors)
    {
        if (legalType != LegalType.Local && request.Local is not null)
        {
            errors.Add("local", "Only send 'local' for a Local registration.");
        }

        if (legalType != LegalType.Foreign && request.Foreign is not null)
        {
            errors.Add("foreign", "Only send 'foreign' for a Foreign registration.");
        }

        if (legalType != LegalType.Business && request.Business is not null)
        {
            errors.Add("business", "Only send 'business' for a Business registration.");
        }
    }

    private static (string?, RegistrationDetails?) LocalTrack(LocalDetails? local, Errors errors)
    {
        if (local is null)
        {
            errors.Add("local", "Local registration details are required.");
            return (null, null);
        }

        var code = local.PersonalCode?.Trim();
        if (!LithuanianPersonalCode.IsValid(code))
        {
            errors.Add("local.personalCode", "Not a valid Lithuanian personal code.");
        }

        return (code, new LocalRegistrationDetails());
    }

    private static (string?, RegistrationDetails?) ForeignTrack(ForeignDetails? foreign, Errors errors)
    {
        if (foreign is null)
        {
            errors.Add("foreign", "Foreign resident details are required.");
            return (null, null);
        }

        var nationality = CountryCode(foreign.Nationality, "foreign.nationality", errors);
        var taxCountry = CountryCode(foreign.TaxCountry, "foreign.taxCountry", errors);
        if (foreign.Status is null)
        {
            errors.Add("foreign.status", "Choose ErasmusStudent or Resident.");
        }

        var university = foreign.Status == ResidentStatus.ErasmusStudent
            ? Text(foreign.University, "foreign.university", 2, 200, errors)
            : Optional(foreign.University, "foreign.university", 200, errors);

        // Only used when there are no errors, so the null-forgiving values are set.
        return (null, new ForeignRegistrationDetails(nationality!, foreign.Status.GetValueOrDefault(), university, taxCountry!));
    }

    private static (string?, RegistrationDetails?) BusinessTrack(BusinessDetails? business, Errors errors)
    {
        if (business is null)
        {
            errors.Add("business", "Company details are required.");
            return (null, null);
        }

        var companyName = Text(business.CompanyName, "business.companyName", 2, 200, errors);

        var registrationCode = business.RegistrationCode?.Trim();
        if (registrationCode is null || !CompanyCodePattern().IsMatch(registrationCode))
        {
            errors.Add("business.registrationCode", "A Lithuanian company code has 9 digits.");
        }

        var vatNumber = business.VatNumber?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(vatNumber) && !VatNumberPattern().IsMatch(vatNumber))
        {
            errors.Add("business.vatNumber", "A Lithuanian VAT number is LT followed by 9 or 12 digits.");
        }

        var industryCode = Optional(business.IndustryCode, "business.industryCode", 10, errors);

        var representativeCode = business.RepresentativePersonalCode?.Trim();
        if (!LithuanianPersonalCode.IsValid(representativeCode))
        {
            errors.Add("business.representativePersonalCode", "Not a valid Lithuanian personal code.");
        }

        var details = new BusinessRegistrationDetails(companyName!, registrationCode!, string.IsNullOrEmpty(vatNumber) ? null : vatNumber, industryCode);
        return (representativeCode, details);
    }

    private static string? Email(string? value, Errors errors)
    {
        var email = value?.Trim();
        if (email is null || email.Length > 255 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
        {
            errors.Add("email", "Enter a valid email address.");
            return null;
        }

        return User.NormalizeEmail(email);
    }

    private static void Password(string? password, Errors errors)
    {
        if (password is null || password.Length is < MinPasswordLength or > 128
            || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            errors.Add("password", $"Use {MinPasswordLength}-128 characters with at least one letter and one digit.");
        }
    }

    private static string? CountryCode(string? value, string field, Errors errors)
    {
        var code = value?.Trim().ToUpperInvariant();
        if (code is not { Length: 2 } || !code.All(char.IsAsciiLetterUpper))
        {
            errors.Add(field, "Use a 2-letter country code, e.g. LT.");
            return null;
        }

        return code;
    }

    private static string? Text(string? value, string field, int min, int max, Errors errors)
    {
        var text = value?.Trim();
        if (text is null || text.Length < min || text.Length > max)
        {
            errors.Add(field, $"Required, {min}-{max} characters.");
            return null;
        }

        return text;
    }

    private static string? Optional(string? value, string field, int max, Errors errors)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.Length > max)
        {
            errors.Add(field, $"At most {max} characters.");
        }

        return text;
    }

    [GeneratedRegex("^[A-Z0-9-]{3,50}$")]
    private static partial Regex DocumentNumberPattern();

    [GeneratedRegex("^[0-9]{9}$")]
    private static partial Regex CompanyCodePattern();

    [GeneratedRegex("^LT([0-9]{9}|[0-9]{12})$")]
    private static partial Regex VatNumberPattern();

    private sealed class Errors
    {
        private readonly Dictionary<string, List<string>> _errors = [];

        public bool Any => _errors.Count > 0;

        public void Add(string field, string message)
        {
            if (!_errors.TryGetValue(field, out var messages))
            {
                _errors[field] = messages = [];
            }

            messages.Add(message);
        }

        public IdentityValidationException ToException() =>
            new(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
    }
}
