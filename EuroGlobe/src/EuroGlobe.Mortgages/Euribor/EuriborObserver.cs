using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Mortgages.Euribor;

/// <summary>Spec Fig. 7 <c>VariableMortgageObserver.update(rate)</c>.</summary>
internal interface IVariableMortgageObserver
{
    Guid MortgageId { get; }

    /// <summary>Recalculates for the new Euribor. Returns the recorded change, or null if nothing changed.</summary>
    RateChange? Update(decimal euribor);
}

/// <summary>Spec Fig. 7 <c>EuriborPublisher</c>: subscribe, unsubscribe, notify.</summary>
internal interface IEuriborPublisher
{
    void Subscribe(Mortgage mortgage);

    void Unsubscribe(Mortgage mortgage);

    /// <summary>
    /// Notifies every subscribed mortgage. The changes are tracked but not saved, so the caller can store them
    /// together with the new Euribor in one transaction.
    /// </summary>
    Task<IReadOnlyList<(Mortgage Mortgage, RateChange Change)>> NotifyObserversAsync(decimal euribor, CancellationToken cancellationToken);
}

/// <summary>Fig. 7's <c>VariableMortgage</c>: wraps one mortgage as an observer.</summary>
internal sealed class VariableMortgageObserver(Mortgage mortgage, IClock clock) : IVariableMortgageObserver
{
    public Guid MortgageId => mortgage.Id;

    public RateChange? Update(decimal euribor) => mortgage.ApplyNewEuribor(euribor, clock.UtcNow);
}

/// <summary>
/// The observer list is the persisted <c>is_subscribed_to_euribor</c> flag (ADR-M012), not an in-memory list: it
/// survives restarts and works with several app instances. Notifying loads the subscribed Active and Delinquent
/// mortgages with their schedules and updates each one.
/// </summary>
internal sealed class EuriborPublisher(MortgagesDbContext db, IClock clock) : IEuriborPublisher
{
    public void Subscribe(Mortgage mortgage) => mortgage.IsSubscribedToEuribor = true;

    public void Unsubscribe(Mortgage mortgage) => mortgage.IsSubscribedToEuribor = false;

    public async Task<IReadOnlyList<(Mortgage Mortgage, RateChange Change)>> NotifyObserversAsync(decimal euribor, CancellationToken cancellationToken)
    {
        var subscribed = await db.Mortgages
            .Include(m => m.Installments)
            .Where(m => m.IsSubscribedToEuribor && (m.State == MortgageState.Active || m.State == MortgageState.Delinquent))
            .ToListAsync(cancellationToken);

        var changes = new List<(Mortgage, RateChange)>();
        foreach (var mortgage in subscribed)
        {
            if (new VariableMortgageObserver(mortgage, clock).Update(euribor) is { } change)
            {
                changes.Add((mortgage, change));
            }
        }

        return changes;
    }
}
