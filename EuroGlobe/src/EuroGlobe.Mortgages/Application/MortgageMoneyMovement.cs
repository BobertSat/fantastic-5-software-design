using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.Extensions.Logging;

namespace EuroGlobe.Mortgages.Application;

/// <summary>
/// ADR-M016, the one place money moves: save the mortgage changes in a transaction, call the Accounts module,
/// commit. A refused money call (<see cref="AccountOperationException"/>) rolls back and is rethrown for the
/// caller to translate; a failed commit after the money moved runs <c>reverse</c> and is audited.
/// Money calls and the commit ignore request cancellation so the sequence can't stop halfway.
/// </summary>
internal sealed class MortgageMoneyMovement(MortgagesDbContext db, MortgageAudit audit, ILogger<MortgageMoneyMovement> logger)
{
    /// <param name="move">Moves the money (credit or debit).</param>
    /// <param name="reverse">Undoes <paramref name="move"/> if the commit fails afterwards.</param>
    /// <param name="amount">For the audit entries.</param>
    public async Task RunAsync(Mortgage mortgage, Func<Task> move, Func<Task> reverse, decimal amount, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveOrConflictAsync(cancellationToken);

        try
        {
            await move();
        }
        catch (AccountOperationException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }

        try
        {
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch (Exception commitError)
        {
            await CompensateAsync(mortgage, reverse, amount, commitError);
            throw;
        }
    }

    private async Task CompensateAsync(Mortgage mortgage, Func<Task> reverse, decimal amount, Exception commitError)
    {
        logger.LogError(commitError, "Commit failed after moving money for mortgage {MortgageId}; reversing it", mortgage.Id);
        try
        {
            await reverse();
            await audit.EventAsync(mortgage, MortgageAudit.Compensation,
                new { reversed = amount, accountId = mortgage.AccountId, reason = commitError.GetType().Name }, CancellationToken.None);
        }
        catch (Exception compensationError)
        {
            // Money moved but the mortgage change isn't stored: needs a person. Audited so it can be found.
            logger.LogCritical(compensationError, "Reversing the money movement of mortgage {MortgageId} failed", mortgage.Id);
            await audit.EventAsync(mortgage, MortgageAudit.CompensationFailed,
                new { amount, accountId = mortgage.AccountId, error = compensationError.Message }, CancellationToken.None);
        }
    }
}
