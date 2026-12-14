using EuroGlobe.Contracts.Events;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Identity.Documents;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Identity.Application;

/// <summary>SCR-02: set up the authenticator app and finish onboarding (spec §3.4, Table 8.1; ADR-S004).</summary>
public interface ITwoFactorService
{
    /// <summary>Creates a new secret (replacing an unconfirmed one) and returns the setup key and QR link.</summary>
    Task<TwoFactorSetup> BeginSetupAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the first code from the app and turns 2FA on. A Pending user becomes Verified and
    /// <see cref="UserVerified"/> is published; a Rejected user stays Rejected. A Pending user without the
    /// documents of their track gets <see cref="KycDocumentsMissingException"/>, and the code isn't used.
    /// </summary>
    Task<TwoFactorStatus> ConfirmSetupAsync(Guid userId, ConfirmTwoFactorRequest request, CancellationToken cancellationToken);
}

internal sealed class TwoFactorService(
    IdentityDbContext db,
    TotpVerifier totp,
    IFieldEncryptor encryptor,
    IEventBus events,
    IAuditLog audit,
    IClock clock,
    IOptions<IdentityModuleOptions> options) : ITwoFactorService
{
    internal const string EnabledAuditAction = "TWO_FACTOR_ENABLED";
    internal const string KycVerifiedAuditAction = "KYC_VERIFIED";

    public async Task<TwoFactorSetup> BeginSetupAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await FindAsync(userId, cancellationToken);
        if (user.TwoFactorEnabled)
        {
            throw TwoFactorStateException.AlreadyEnabled();
        }

        var secret = Base32.Encode(Totp.NewSecret());
        user.TwoFactorSecret = encryptor.Encrypt(secret, EncryptionPurpose.TwoFactorSecret);
        user.TwoFactorLastUsedStep = null;
        await db.SaveChangesAsync(cancellationToken);

        return new TwoFactorSetup
        {
            SetupKey = Totp.FormatSetupKey(secret),
            OtpAuthUri = Totp.OtpAuthUri(options.Value.Jwt.Issuer, user.Email, secret),
        };
    }

    public async Task<TwoFactorStatus> ConfirmSetupAsync(Guid userId, ConfirmTwoFactorRequest request, CancellationToken cancellationToken)
    {
        var user = await FindAsync(userId, cancellationToken);
        if (user.TwoFactorEnabled)
        {
            throw TwoFactorStateException.AlreadyEnabled();
        }

        if (user.TwoFactorSecret is null)
        {
            throw TwoFactorStateException.NotStarted();
        }

        // Before the code is checked, so a user sent back to the upload step doesn't use up a code (ADR-S004).
        if (user.KycStatus == KycStatus.Pending)
        {
            await RequireDocumentsAsync(user, cancellationToken);
        }

        if (!totp.TryUse(user, request.Code))
        {
            throw new TwoFactorCodeRejectedException();
        }

        user.TwoFactorEnabled = true;
        var verified = user.KycStatus == KycStatus.Pending;
        if (verified)
        {
            user.KycStatus = KycStatus.Verified;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request confirmed with the same code at the same moment.
            throw new TwoFactorCodeRejectedException();
        }

        await audit.LogAsync(user.Id, EnabledAuditAction, "User", user.Id.ToString(), null, cancellationToken);
        if (verified)
        {
            await audit.LogAsync(user.Id, KycVerifiedAuditAction, "User", user.Id.ToString(), null, cancellationToken);
            await events.PublishAsync(new UserVerified(user.Id, user.Email, clock.UtcNow));
        }

        return new TwoFactorStatus { TwoFactorEnabled = true, KycStatus = user.KycStatus };
    }

    /// <summary>
    /// Becoming Verified opens the primary account (<see cref="UserVerified"/>), so the documents of the user's
    /// track must be on file first. The web app's document step alone could be skipped by opening /setup-2fa.
    /// </summary>
    private async Task RequireDocumentsAsync(User user, CancellationToken cancellationToken)
    {
        var uploaded = await db.KycDocuments
            .Where(d => d.UserId == user.Id)
            .Select(d => d.Kind)
            .Distinct()
            .ToListAsync(cancellationToken);
        var missing = KycDocumentRequirements.RequiredFor(user.LegalType).Except(uploaded).ToList();
        if (missing.Count > 0)
        {
            throw new KycDocumentsMissingException(missing);
        }
    }

    private async Task<User> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
        ?? throw new IdentityUnauthenticatedException();
}
