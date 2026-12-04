using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Vaults.Application;

// Lets a demo fund a vault while the temporary gateway can't receive bank transfers (ADR-V002).
internal sealed class VaultDemoService(VaultsDbContext db, IVaultAccountGateway gateway, IAuditLog audit) : IVaultDemoService
{
    internal const string DemoFundingUnavailable = "DEMO_FUNDING_UNAVAILABLE";

    public async Task<DemoDepositView> DepositAsync(Guid vaultId, decimal amount, CancellationToken cancellationToken = default)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw VaultValidationException.For("amount", "Must be above 0 with at most 2 decimal places.");
        }

        var vault = await db.Vaults.AsNoTracking().SingleOrDefaultAsync(v => v.Id == vaultId, cancellationToken)
            ?? throw VaultNotFoundException.Vault(vaultId);
        if (vault is not { Status: VaultStatus.Active, AccountId: { } accountId })
        {
            throw new VaultConflictException(VaultErrorCodes.InvalidVaultState, "Only an active vault has an account to deposit into.");
        }

        if (gateway is not IVaultDemoFunding funding)
        {
            throw new VaultNotFoundException(DemoFundingUnavailable, "Demo deposits work only with the temporary in-memory account gateway.");
        }

        try
        {
            await funding.DepositAsync(accountId, amount, cancellationToken);
            await audit.LogAsync(null, "VAULT_DEMO_DEPOSIT", VaultService.EntityType, vault.Id.ToString(),
                $"{VaultService.Money(amount)} {vault.Currency}", cancellationToken);
            return new DemoDepositView(vault.Id,
                await gateway.GetBalanceAsync(accountId, cancellationToken),
                await gateway.GetAvailableBalanceAsync(accountId, cancellationToken));
        }
        catch (VaultAccountException ex)
        {
            throw VaultService.AccountUnavailable(ex);
        }
    }
}
