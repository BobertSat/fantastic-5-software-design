using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Vaults.Application.Withdrawals;

// What every ending of a request shares (vote, chain, expiry job): giving the reserved money back, the audit entry and the notice.
internal sealed class WithdrawalOutcomes(
    IVaultAccountGateway gateway,
    IAuditLog audit,
    IVaultNotifier notifier,
    ILogger<WithdrawalOutcomes> logger)
{
    internal const string EntityType = "VaultWithdrawal";

    public async Task ReleaseAsync(Vault vault, WithdrawalRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await gateway.ReleaseAsync(vault.AccountId!.Value, request.Amount, cancellationToken);
        }
        catch (VaultAccountException ex)
        {
            throw VaultService.AccountUnavailable(ex);
        }
    }

    // Called after the commit: the money has moved, so neither a cancelled request nor a failing notifier may undo the bookkeeping.
    public async Task AnnounceAsync(
        Vault vault,
        WithdrawalRequest request,
        Guid? actor,
        string action,
        string? details,
        VaultNotificationKind? kind)
    {
        await audit.LogAsync(actor, action, EntityType, request.Id.ToString(),
            details ?? $"{VaultService.Money(request.Amount)} {vault.Currency} to {request.ToIban} (vault {vault.Id})", CancellationToken.None);
        if (kind is null)
        {
            return;
        }

        var recipients = vault.Members
            .Where(m => m.Status == MemberStatus.Active && (kind != VaultNotificationKind.WithdrawalCreated || m.UserId != request.RequestedBy))
            .Select(m => m.UserId)
            .ToList();
        try
        {
            await notifier.NotifyAsync(new VaultNotification(kind.Value, vault.Id, request.Id, recipients), CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not notify the members of vault {VaultId} about withdrawal {WithdrawalId}", vault.Id, request.Id);
        }
    }
}
