using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Domain;
using EuroGlobe.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Identity.Application;

/// <summary>The shared <see cref="IKycStatusService"/> (ADR-S001), read from <c>identity.users.kyc_status</c>.</summary>
internal sealed class KycStatusService(IdentityDbContext db) : IKycStatusService
{
    public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default) =>
        db.Users.AnyAsync(u => u.Id == userId && u.KycStatus == KycStatus.Verified, cancellationToken);
}
