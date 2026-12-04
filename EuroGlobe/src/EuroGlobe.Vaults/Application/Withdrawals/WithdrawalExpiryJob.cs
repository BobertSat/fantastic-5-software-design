using EuroGlobe.Contracts.Jobs;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Vaults.Application.Withdrawals;

/// <summary>
/// Expires withdrawal requests whose 24 hours are over and gives their reserved money back (spec §4.3, §9.5;
/// ADR-V006). Each request is handled under its row lock, so a vote and the job can't both decide it.
/// </summary>
internal sealed class WithdrawalExpiryJob(
    VaultsDbContext db,
    WithdrawalOutcomes outcomes,
    ILogger<WithdrawalExpiryJob> logger) : IRecurringJob
{
    internal const int BatchSize = 100;

    public string Name => "vault-withdrawal-expiry";

    public JobSchedule Schedule => JobSchedule.Every(TimeSpan.FromMinutes(5));

    public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        var now = context.Clock.UtcNow;

        // Handled requests drop out of the query (no longer Pending) and failed ones are excluded, so every batch is new work.
        var failed = new List<Guid>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var due = await db.Withdrawals.AsNoTracking()
                .Where(w => w.Status == WithdrawalStatus.Pending && w.ExpiresAt <= now && !failed.Contains(w.Id))
                .OrderBy(w => w.ExpiresAt)
                .ThenBy(w => w.Id)
                .Select(w => w.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (due.Count == 0)
            {
                return;
            }

            foreach (var id in due)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await TryExpireAsync(id, now, context, cancellationToken))
                {
                    failed.Add(id);
                }
            }

            db.ChangeTracker.Clear();
        }
    }

    private async Task<bool> TryExpireAsync(Guid withdrawalId, DateTimeOffset now, JobContext context, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var request = await db.LockWithdrawalAsync(withdrawalId, cancellationToken);
        if (request is not { Status: WithdrawalStatus.Pending } || !request.IsExpiredAt(now))
        {
            // A vote decided it while this run was waiting for the lock.
            return true;
        }

        var vault = await db.Vaults.AsNoTracking().Include(v => v.Members).SingleAsync(v => v.Id == request.VaultId, cancellationToken);
        request.Expire(now);
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            await outcomes.ReleaseAsync(vault, request, cancellationToken);
        }
        catch (VaultRuleViolationException ex)
        {
            // Still Pending after the rollback, so the next run tries again.
            logger.LogWarning(ex, "Could not release expired withdrawal {WithdrawalId} of vault {VaultId}", request.Id, vault.Id);
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            context.ReportFailed();
            return false;
        }

        // The money is released: record it even if the run is being cancelled.
        await transaction.CommitAsync(CancellationToken.None);
        await outcomes.AnnounceAsync(vault, request, null, "VAULT_WITHDRAWAL_EXPIRED", null, VaultNotificationKind.WithdrawalExpired);
        context.ReportProcessed();
        return true;
    }
}
