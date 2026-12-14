namespace EuroGlobe.Vaults.Application;

public interface IVaultService
{
    Task<VaultView> CreateAsync(CreateVaultRequest request, CancellationToken cancellationToken = default);

    Task<VaultView> InviteAsync(Guid vaultId, Guid userId, CancellationToken cancellationToken = default);

    /// <summary>SCR-16: invites the verified customer with this e-mail (ADR-S008); 400 on the <c>email</c> field if there is none.</summary>
    Task<VaultView> InviteByEmailAsync(Guid vaultId, string? email, CancellationToken cancellationToken = default);

    Task<VaultView> AcceptAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<VaultView> DeclineAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<VaultView> FinalizeAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VaultView>> GetMyVaultsAsync(CancellationToken cancellationToken = default);

    Task<VaultView> GetAsync(Guid vaultId, CancellationToken cancellationToken = default);
}
