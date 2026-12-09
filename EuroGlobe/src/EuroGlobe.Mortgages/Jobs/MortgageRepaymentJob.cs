using EuroGlobe.Contracts.Jobs;
using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Jobs;

/// <summary>
/// The daily repayment run (ADR-M009, ADR-M010; our commitment: "A daily background job will detect missed
/// payments and move the mortgage to Delinquent, and back to Active once paid"). Each mortgage is handled in its own
/// DI scope, so one failure (logged and counted) never stops the others. Time comes only from the job's clock, so
/// the demo's simulated clock drives it.
/// </summary>
internal sealed class MortgageRepaymentJob(
    MortgagesDbContext db,
    IServiceScopeFactory scopes,
    IOptions<MortgageOptions> options,
    ILogger<MortgageRepaymentJob> logger) : IRecurringJob
{
    public const string JobName = "mortgage-repayments";

    public string Name => JobName;

    public JobSchedule Schedule => JobSchedule.DailyAt(options.Value.RepaymentJobTimeUtc);

    public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        var ids = await db.Mortgages.AsNoTracking()
            .Where(m => m.State == MortgageState.Active || m.State == MortgageState.Delinquent)
            .OrderBy(m => m.Id)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        var today = context.Clock.Today;
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var outcome = await scope.ServiceProvider.GetRequiredService<MortgageRepaymentProcessor>()
                    .ProcessAsync(id, today, context.Clock.UtcNow, cancellationToken);
                if (outcome != RepaymentOutcome.NothingDue)
                {
                    context.ReportProcessed();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Repayment run failed for mortgage {MortgageId}; it is retried on the next run", id);
                context.ReportFailed();
            }
        }
    }
}
