namespace EuroGlobe.Vaults.Application;

public interface IVaultService
{
    Task<VaultView> CreateAsync(CreateVaultRequest request, CancellationToken cancellationToken = default);

    Task<VaultView> InviteAsync(Guid vaultId, Guid userId, CancellationToken cancellationToken = default);

    Task<VaultView> AcceptAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<VaultView> DeclineAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<VaultView> FinalizeAsync(Guid vaultId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VaultView>> GetMyVaultsAsync(CancellationToken cancellationToken = default);

    Task<VaultView> GetAsync(Guid vaultId, CancellationToken cancellationToken = default);
}

public interface IVaultDemoService
{
    Task<DemoDepositView> DepositAsync(Guid vaultId, decimal amount, CancellationToken cancellationToken = default);
}
