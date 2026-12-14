using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Vaults.Application;

/// <summary>The SCR-05 vault lines for member 5's dashboard (ADR-V007).</summary>
internal sealed class VaultSummaryService(
    VaultsDbContext db,
    IVaultAccountGateway gateway,
    IClock clock,
    ILogger<VaultSummaryService> logger) : IVaultSummaryService
{
    public async Task<IReadOnlyList<VaultSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var vaults = await db.Vaults.AsNoTracking()
            .Where(v => v.Members.Any(m => m.UserId == userId && m.Status == MemberStatus.Active))
            .OrderByDescending(v => v.CreatedAt)
            .ThenBy(v => v.Id)
            .Select(v => new { v.Id, v.Name, v.Status, v.AccountId, v.Iban })
            .ToListAsync(cancellationToken);
        if (vaults.Count == 0)
        {
            return [];
        }

        // The expiry job may not have run yet, so a request past its expiry time no longer counts as open.
        var now = clock.UtcNow;
        var ids = vaults.Select(v => v.Id).ToList();
        var open = await db.Withdrawals.AsNoTracking()
            .Where(w => ids.Contains(w.VaultId) && w.Status == WithdrawalStatus.Pending && w.ExpiresAt > now)
            .Select(w => new { w.VaultId, Voted = w.Approvals.Any(a => a.UserId == userId) })
            .ToListAsync(cancellationToken);

        var summaries = new List<VaultSummary>(vaults.Count);
        foreach (var vault in vaults)
        {
            var (balance, available) = await ReadBalancesAsync(vault.Id, vault.Status, vault.AccountId, cancellationToken);
            var requests = open.Where(w => w.VaultId == vault.Id).ToList();
            summaries.Add(new VaultSummary(
                vault.Id, vault.Name, vault.Status.ToString(), balance, available,
                requests.Count, requests.Count(w => !w.Voted), vault.AccountId, vault.Iban));
        }

        return summaries;
    }

    private async Task<(decimal? Balance, decimal? Available)> ReadBalancesAsync(
        Guid vaultId, VaultStatus status, Guid? accountId, CancellationToken cancellationToken)
    {
        if (status != VaultStatus.Active || accountId is not { } id)
        {
            return (null, null);
        }

        try
        {
            return (await gateway.GetBalanceAsync(id, cancellationToken), await gateway.GetAvailableBalanceAsync(id, cancellationToken));
        }
        catch (VaultAccountException ex)
        {
            // One unreadable account mustn't hide the user's other vaults.
            logger.LogWarning(ex, "Could not read the account of vault {VaultId}", vaultId);
            return (null, null);
        }
    }
}
