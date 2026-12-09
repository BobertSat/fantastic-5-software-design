using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Mortgages.Application;

/// <summary>Loads a customer's own mortgage: 404 if it doesn't exist, 403 if it belongs to someone else.</summary>
internal sealed class MortgageAccess(MortgagesDbContext db)
{
    /// <param name="forUpdate">Tracked (to change and save) or read-only.</param>
    /// <param name="withInstallments">Also load the schedule.</param>
    public async Task<Mortgage> FindOwnedAsync(Guid userId, Guid mortgageId, bool forUpdate, bool withInstallments, CancellationToken cancellationToken)
    {
        IQueryable<Mortgage> query = forUpdate ? db.Mortgages : db.Mortgages.AsNoTracking();
        if (withInstallments)
        {
            query = query.Include(m => m.Installments);
        }

        var mortgage = await query.FirstOrDefaultAsync(m => m.Id == mortgageId, cancellationToken)
            ?? throw new MortgageNotFoundException(mortgageId);

        return mortgage.UserId == userId
            ? mortgage
            : throw new MortgageAccessDeniedException("This mortgage belongs to another customer.");
    }
}

/// <summary>Writes mortgage events to the shared append-only audit log (NFR §3.4, ADR-M006).</summary>
internal sealed class MortgageAudit(IAuditLog audit)
{
    public const string StateChanged = "MORTGAGE_STATE_CHANGED";
    public const string RateSelected = "MORTGAGE_RATE_SELECTED";
    public const string Disbursed = "MORTGAGE_DISBURSED";
    public const string Compensation = "MORTGAGE_COMPENSATION";
    public const string CompensationFailed = "MORTGAGE_COMPENSATION_FAILED";
    public const string RateChanged = "MORTGAGE_RATE_CHANGED";
    public const string InstallmentsPaid = "MORTGAGE_INSTALLMENTS_PAID";
    public const string EarlyRepaid = "MORTGAGE_EARLY_REPAYMENT";

    /// <summary>One entry per transition recorded since the mortgage was loaded.</summary>
    public async Task TransitionsAsync(Mortgage mortgage, CancellationToken cancellationToken)
    {
        foreach (var transition in mortgage.DequeueNewTransitions())
        {
            await EventAsync(mortgage, StateChanged,
                new { from = transition.FromState, to = transition.ToState, transition.Reason, transition.Actor }, cancellationToken);
        }
    }

    public Task EventAsync(Mortgage mortgage, string action, object details, CancellationToken cancellationToken) =>
        audit.LogAsync(mortgage.UserId, action, "Mortgage", mortgage.Id.ToString(), JsonSerializer.Serialize(details), cancellationToken);
}
