using System.Text.Json;
using System.Text.Json.Serialization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Kyc;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EuroGlobe.Identity.Application;

/// <summary>Multi-track registration with automated KYC/AML checks (spec §2.1 Must 1, SCR-01A/B/C, §9.3).</summary>
public interface IRegistrationService
{
    /// <summary>
    /// Validates the form, runs the KYC checks and stores the user as Pending (checks passed, 2FA setup next) or
    /// Rejected (ADR-S003).
    /// </summary>
    Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken);
}

internal sealed class RegistrationService(
    IdentityDbContext db,
    KycFacade kyc,
    IPasswordHasher<User> passwordHasher,
    IFieldEncryptor encryptor,
    IAuditLog audit,
    IClock clock) : IRegistrationService
{
    internal const string RegisteredAuditAction = "USER_REGISTERED";
    internal const string KycRejectedAuditAction = "KYC_REJECTED";

    private static readonly JsonSerializerOptions DetailsJson = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public async Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        var data = RegistrationValidator.Validate(request);

        if (await db.Users.AnyAsync(u => u.Email == data.Email, cancellationToken))
        {
            throw new EmailAlreadyRegisteredException();
        }

        var decision = await kyc.CheckAsync(ToApplicant(data), cancellationToken);
        var now = clock.UtcNow;

        var user = new User
        {
            Email = data.Email,
            FullName = data.FullName,
            LegalType = data.LegalType,
            KycStatus = decision.Passed ? KycStatus.Pending : KycStatus.Rejected,
            PersonalCode = data.PersonalCode is null ? null : encryptor.Encrypt(data.PersonalCode, EncryptionPurpose.PersonalCode),
            Country = data.Country,
            Phone = data.Phone,
            Address = data.Address,
            CreatedAt = now,
        };
        user.PasswordHash = passwordHasher.HashPassword(user, data.Password);

        db.Users.Add(user);
        db.KycRecords.Add(new KycRecord
        {
            UserId = user.Id,
            DocumentType = data.DocumentType,
            DocumentNumber = encryptor.Encrypt(data.DocumentNumber, EncryptionPurpose.DocumentNumber),
            Details = JsonSerializer.Serialize<object>(data.Details, DetailsJson),
            Passed = decision.Passed,
            RejectionReasons = [.. decision.RejectionReasons],
            ConsentGivenAt = now,
            CheckedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another request registered the same email between the check above and this insert.
            throw new EmailAlreadyRegisteredException();
        }

        await audit.LogAsync(user.Id, RegisteredAuditAction, "User", user.Id.ToString(),
            $"legalType={user.LegalType}; kycStatus={user.KycStatus}", cancellationToken);
        if (!decision.Passed)
        {
            await audit.LogAsync(user.Id, KycRejectedAuditAction, "User", user.Id.ToString(),
                string.Join(", ", decision.RejectionReasons), cancellationToken);
        }

        return new RegistrationResult { UserId = user.Id, KycStatus = user.KycStatus, RejectionReasons = decision.RejectionReasons };
    }

    private static KycApplicant ToApplicant(ValidRegistration data) => new(
        data.LegalType,
        data.FullName,
        data.Country,
        data.DocumentType,
        data.DocumentNumber,
        data.PersonalCode,
        data.Details is BusinessRegistrationDetails business ? business.RegistrationCode : null);
}
