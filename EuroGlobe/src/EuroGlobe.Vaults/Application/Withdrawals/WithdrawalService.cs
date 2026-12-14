using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Vaults.Application.Withdrawals;

/// <summary>
/// Vault withdrawals (spec §9.5, SCR-17–20): a request reserves the money, each member signs a vote with a TOTP,
/// and the approval chain pays out once the threshold is reached. Votes on one request run under a row lock (ADR-V005).
/// </summary>
internal sealed class WithdrawalService(
    VaultsDbContext db,
    ICurrentUser currentUser,
    IScaService sca,
    IVaultAccountGateway gateway,
    WithdrawalChain chain,
    WithdrawalOutcomes outcomes,
    IClock clock,
    IOptions<VaultsOptions> options,
    ILogger<WithdrawalService> logger) : IWithdrawalService
{
    public async Task<WithdrawalCreatedView> CreateAsync(Guid vaultId, CreateWithdrawalRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        var vault = await LoadForMemberAsync(vaultId, userId, cancellationToken);
        if (vault is not { Status: VaultStatus.Active, AccountId: { } accountId })
        {
            throw new VaultConflictException(VaultErrorCodes.InvalidVaultState, "Withdrawals need an active vault.");
        }

        await RequireTotpAsync(userId, request.TotpCode, cancellationToken);

        var withdrawal = WithdrawalRequest.Create(vault.Id, userId, request.Amount ?? 0m, request.ToIban, request.Reason,
            clock.UtcNow, options.Value.WithdrawalExpiry);
        if (withdrawal.ToIban == vault.Iban)
        {
            throw VaultValidationException.For("toIban", "Must be another account than the vault's own.");
        }

        await ReserveAsync(accountId, withdrawal.Amount, cancellationToken);
        db.Withdrawals.Add(withdrawal);
        try
        {
            // The money is reserved now, so the save must not be cancelled half-way.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch
        {
            await TryReleaseAfterFailedSaveAsync(vault, withdrawal);
            throw;
        }

        await outcomes.AnnounceAsync(vault, withdrawal, userId, "VAULT_WITHDRAWAL_REQUESTED",
            $"{VaultService.Money(withdrawal.Amount)} {vault.Currency} to {withdrawal.ToIban}: {withdrawal.Reason}", VaultNotificationKind.WithdrawalCreated);
        return new WithdrawalCreatedView(withdrawal.Id, withdrawal.Status, withdrawal.ApprovalCount, vault.Threshold, withdrawal.ExpiresAt);
    }

    public async Task<WithdrawalDecisionView> DecideAsync(
        Guid vaultId,
        Guid withdrawalId,
        WithdrawalDecision? decision,
        string? totpCode,
        CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        if (decision is null)
        {
            throw VaultValidationException.For("decision", "Must be Approve or Reject.");
        }

        var vault = await LoadForMemberAsync(vaultId, userId, cancellationToken);
        await RequireTotpAsync(userId, totpCode, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var request = await db.LockWithdrawalAsync(withdrawalId, cancellationToken);
        if (request is null || request.VaultId != vault.Id)
        {
            throw VaultNotFoundException.Withdrawal(withdrawalId);
        }

        var now = clock.UtcNow;
        if (request.Status == WithdrawalStatus.Pending && request.IsExpiredAt(now))
        {
            // Nobody may vote after the 24 hours, even before the expiry job has run: expire it now.
            request.Expire(now);
            await db.SaveChangesAsync(cancellationToken);
            await outcomes.ReleaseAsync(vault, request, cancellationToken);
            await transaction.CommitAsync(CancellationToken.None);
            await outcomes.AnnounceAsync(vault, request, null, "VAULT_WITHDRAWAL_EXPIRED", null, VaultNotificationKind.WithdrawalExpired);
            throw new VaultConflictException(VaultErrorCodes.WithdrawalExpired, "The 24 hours to approve this request are over.");
        }

        if (decision == WithdrawalDecision.Reject)
        {
            request.Reject(userId, now);
            await db.SaveChangesAsync(cancellationToken);
            await outcomes.ReleaseAsync(vault, request, cancellationToken);
            await transaction.CommitAsync(CancellationToken.None);
            await outcomes.AnnounceAsync(vault, request, userId, "VAULT_WITHDRAWAL_REJECTED",
                userId == request.RequestedBy ? "Cancelled by the member who requested it" : null, VaultNotificationKind.WithdrawalRejected);
            return ToDecision(vault, request);
        }

        request.Approve(userId, now);
        if (request.ApprovalCount < vault.Threshold)
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await outcomes.AnnounceAsync(vault, request, userId, "VAULT_WITHDRAWAL_APPROVED", null, null);
            return ToDecision(vault, request);
        }

        var result = await chain.RunAsync(vault, request, cancellationToken);
        if (result.Succeeded)
        {
            request.MarkExecuted(now);
            await db.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            await outcomes.AnnounceAsync(vault, request, userId, "VAULT_WITHDRAWAL_APPROVED", null, null);
            await outcomes.AnnounceAsync(vault, request, userId, "VAULT_WITHDRAWAL_EXECUTED", null, VaultNotificationKind.WithdrawalExecuted);
            return ToDecision(vault, request);
        }

        request.Fail($"{result.StoppedBy}: {result.Reason}", now);
        await db.SaveChangesAsync(cancellationToken);
        await outcomes.ReleaseAsync(vault, request, cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
        await outcomes.AnnounceAsync(vault, request, userId, "VAULT_WITHDRAWAL_APPROVED", null, null);
        await outcomes.AnnounceAsync(vault, request, userId, "VAULT_WITHDRAWAL_FAILED", request.FailureReason, VaultNotificationKind.WithdrawalRejected);
        return ToDecision(vault, request);
    }

    public async Task<IReadOnlyList<WithdrawalView>> ListAsync(Guid vaultId, CancellationToken cancellationToken = default)
    {
        var vault = await LoadForMemberAsync(vaultId, currentUser.RequireUserId(), cancellationToken);
        var requests = await db.Withdrawals.AsNoTracking()
            .Include(w => w.Approvals)
            .Where(w => w.VaultId == vault.Id)
            .OrderByDescending(w => w.CreatedAt)
            .ThenBy(w => w.Id)
            .ToListAsync(cancellationToken);
        return requests.Select(r => ToView(vault, r)).ToList();
    }

    public async Task<WithdrawalView> GetAsync(Guid vaultId, Guid withdrawalId, CancellationToken cancellationToken = default)
    {
        var vault = await LoadForMemberAsync(vaultId, currentUser.RequireUserId(), cancellationToken);
        var request = await db.Withdrawals.AsNoTracking().Include(w => w.Approvals)
            .SingleOrDefaultAsync(w => w.Id == withdrawalId && w.VaultId == vault.Id, cancellationToken);
        return request is null ? throw VaultNotFoundException.Withdrawal(withdrawalId) : ToView(vault, request);
    }

    // Withdrawals are for Active members only (spec §11.2); anyone else is told the vault doesn't exist.
    private async Task<Vault> LoadForMemberAsync(Guid vaultId, Guid userId, CancellationToken cancellationToken)
    {
        var vault = await db.Vaults.AsNoTracking().Include(v => v.Members).SingleOrDefaultAsync(v => v.Id == vaultId, cancellationToken);
        return vault is not null && vault.IsActiveMember(userId) ? vault : throw VaultNotFoundException.Vault(vaultId);
    }

    private async Task RequireTotpAsync(Guid userId, string? totpCode, CancellationToken cancellationToken)
    {
        if (!await sca.VerifyTotpAsync(userId, totpCode ?? "", cancellationToken))
        {
            throw new VaultForbiddenException(VaultErrorCodes.InvalidTotp, "The TOTP code is not valid.");
        }
    }

    private async Task ReserveAsync(Guid accountId, decimal amount, CancellationToken cancellationToken)
    {
        try
        {
            var available = await gateway.GetAvailableBalanceAsync(accountId, cancellationToken);
            if (amount > available)
            {
                throw InsufficientFunds(amount, available);
            }

            // The gateway checks again atomically: two requests at once can't both take the same money.
            await gateway.ReserveAsync(accountId, amount, cancellationToken);
        }
        catch (VaultAccountException ex) when (ex.Code == VaultAccountException.InsufficientFunds)
        {
            throw new VaultRuleViolationException(VaultErrorCodes.InsufficientFunds, ex.Message, ex);
        }
        catch (VaultAccountException ex)
        {
            throw VaultService.AccountUnavailable(ex);
        }
    }

    private async Task TryReleaseAfterFailedSaveAsync(Vault vault, WithdrawalRequest withdrawal)
    {
        try
        {
            await gateway.ReleaseAsync(vault.AccountId!.Value, withdrawal.Amount, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reserved {Amount} on vault {VaultId} but could not save or release it", withdrawal.Amount, vault.Id);
        }
    }

    private static VaultRuleViolationException InsufficientFunds(decimal amount, decimal available) =>
        new(VaultErrorCodes.InsufficientFunds,
            $"The vault has {VaultService.Money(available)} available; {VaultService.Money(amount)} was requested.");

    private static WithdrawalDecisionView ToDecision(Vault vault, WithdrawalRequest request) =>
        new(request.Status, request.ApprovalCount, vault.Threshold, request.FailureReason, ChainSteps.FailedStepOf(request.FailureReason));

    private static WithdrawalView ToView(Vault vault, WithdrawalRequest r) => new(
        r.Id, r.VaultId, r.RequestedBy, r.Amount, r.ToIban, r.Reason, r.Status, r.ApprovalCount, vault.Threshold,
        r.CreatedAt, r.ExpiresAt, r.DecidedAt, r.FailureReason, ChainSteps.FailedStepOf(r.FailureReason),
        r.Approvals.OrderBy(a => a.At).ThenBy(a => a.UserId).Select(a => new WithdrawalVoteView(a.UserId, a.Decision, a.At)).ToList());
}
