using System.Globalization;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Jobs;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Leasing.Application;

/// <summary>
/// Monthly billing (ADR-L005): once a day, takes at most one due payment from each active contract and
/// closes the contract after its last one. A contract that couldn't be charged is retried the next day.
/// </summary>
internal sealed class LeasingBillingJob(
    LeasingDbContext db,
    IAccountService accounts,
    IAuditLog audit,
    ILogger<LeasingBillingJob> logger) : IRecurringJob
{
    internal const int BatchSize = 100;

    public string Name => "leasing-billing";

    public JobSchedule Schedule => JobSchedule.DailyAt(new TimeOnly(2, 0));

    public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        var today = context.Clock.Today;

        // Charged contracts drop out of the query (paid today), failed ones are excluded here, so every
        // batch is new work and the loop ends.
        var failed = new List<Guid>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = await db.Contracts
                .Where(c => c.State == LeasingState.Active
                    && c.NextBillingDate <= today
                    && (c.LastPaymentOn == null || c.LastPaymentOn < today)
                    && !failed.Contains(c.Id))
                .OrderBy(c => c.NextBillingDate)
                .ThenBy(c => c.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                return;
            }

            foreach (var contract in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await TryChargeAsync(contract, today, context, cancellationToken))
                {
                    failed.Add(contract.Id);
                }
            }

            db.ChangeTracker.Clear();
        }
    }

    private async Task<bool> TryChargeAsync(LeasingContract contract, DateOnly today, JobContext context, CancellationToken cancellationToken)
    {
        var payment = contract.PaymentsMade + 1;
        try
        {
            await LeasingPayments.DebitAsync(accounts, contract, payment, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Its billing date doesn't move, so tomorrow's run tries again.
            var code = (ex as AccountOperationException)?.Code ?? ex.GetType().Name;
            logger.LogWarning(ex, "Could not bill leasing contract {ContractId}, payment {Payment}: {AccountCode}", contract.Id, payment, code);
            context.ReportFailed();
            return false;
        }

        contract.RecordPayment(today);

        // The money has moved: record it even if the run is being cancelled.
        await audit.LogAsync(contract.UserId, "LEASING_PAYMENT", LeasingService.EntityType, contract.Id.ToString(),
            $"Payment {payment} of {contract.TermMonths}: {contract.MonthlyFee.ToString("0.00", CultureInfo.InvariantCulture)} {LeasingService.LeasingCurrency}",
            CancellationToken.None);
        if (contract.IsFullyPaid)
        {
            contract.Close();
            await audit.LogAsync(contract.UserId, "LEASING_CLOSED", LeasingService.EntityType, contract.Id.ToString(),
                "Fully paid", CancellationToken.None);
        }

        await db.SaveChangesAsync(CancellationToken.None);
        context.ReportProcessed();
        return true;
    }
}
