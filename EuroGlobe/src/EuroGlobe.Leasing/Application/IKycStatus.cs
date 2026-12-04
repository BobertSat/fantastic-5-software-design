namespace EuroGlobe.Leasing.Application;

internal interface IKycStatus
{
    Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default);
}

// Placeholder until the identity module offers KYC status (ADR-L004): everyone is verified except the listed users.
internal sealed class ConfiguredKycStatus(LeasingOptions options) : IKycStatus
{
    public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(!options.Kyc.UnverifiedUserIds.Contains(userId));
}
