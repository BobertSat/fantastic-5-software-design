using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Security;

/// <summary>
/// The real <see cref="IScaService"/> (spec §3.4 SCA; ADR-S004), replacing the Accounts module's mock that accepted
/// any 6 digits. True only for a user with 2FA set up and a correct code that hasn't been used before.
/// </summary>
internal sealed class TotpScaService(IdentityDbContext db, TotpVerifier totp) : IScaService
{
    public async Task<bool> VerifyTotpAsync(Guid userId, string totpCode, CancellationToken cancellationToken = default)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is not { TwoFactorEnabled: true } || !totp.TryUse(user, totpCode))
        {
            return false;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request used a code for this user at the same moment; let the caller ask again.
            return false;
        }
    }
}
