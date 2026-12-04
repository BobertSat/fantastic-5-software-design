namespace EuroGlobe.Contracts.Interfaces;

/// <summary>
/// Whether a user has passed KYC (ADR-S001). Spec §11.1: if KYC is incomplete, accounts, mortgages,
/// leasing, cards and transfers return 422. The Identity module implements it.
/// </summary>
public interface IKycStatusService
{
    /// <summary><c>true</c> only when the user's KYC status is verified; unknown users are not verified.</summary>
    Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default);
}