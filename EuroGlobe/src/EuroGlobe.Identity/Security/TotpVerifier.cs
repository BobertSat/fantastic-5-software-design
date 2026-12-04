using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Security;

/// <summary>
/// Checks a user's 6-digit code and marks its time step as used, so the same code works only once (RFC 6238 §5.2).
/// The caller saves the user; the row version then stops two requests from both using one code (ADR-S004).
/// </summary>
internal sealed class TotpVerifier(TimeProvider time, IFieldEncryptor encryptor)
{
    public bool TryUse(User user, string? code)
    {
        if (user.TwoFactorSecret is null || string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var secret = Base32.Decode(encryptor.Decrypt(user.TwoFactorSecret, EncryptionPurpose.TwoFactorSecret));
        var step = Totp.MatchingStep(secret, code.Trim(), time.GetUtcNow());
        if (step is null || step <= user.TwoFactorLastUsedStep)
        {
            return false;
        }

        user.TwoFactorLastUsedStep = step;
        return true;
    }
}
