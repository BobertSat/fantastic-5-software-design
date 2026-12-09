using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Mortgages.Euribor;

/// <summary>Demo/admin tool: read and set Euribor (ADR-M011, ADR-J006).</summary>
public interface IEuriborService
{
    Task<EuriborOverview> GetAsync(CancellationToken cancellationToken);

    /// <summary>Stores the new rate and recalculates every subscribed variable-rate mortgage, all in one transaction.</summary>
    Task<EuriborUpdateResult> SetAsync(SetEuriborRequest request, string setBy, CancellationToken cancellationToken);
}

public sealed class SetEuriborRequest
{
    /// <summary>Fraction, e.g. 0.0375 for 3.75 %.</summary>
    /// <example>0.0375</example>
    public decimal? Rate { get; init; }
}

public sealed class EuriborOverview
{
    public required decimal Current { get; init; }

    /// <summary>True while no rate has been set and the configured default applies.</summary>
    public required bool IsDefault { get; init; }

    public required IReadOnlyList<EuriborHistoryItem> History { get; init; }
}

public sealed class EuriborHistoryItem
{
    public required decimal Rate { get; init; }

    public required DateTimeOffset EffectiveAt { get; init; }

    public required string SetBy { get; init; }
}

public sealed class EuriborUpdateResult
{
    public required decimal Rate { get; init; }

    public required DateTimeOffset EffectiveAt { get; init; }

    /// <summary>How many variable-rate mortgages got a new installment.</summary>
    public required int MortgagesUpdated { get; init; }
}

internal sealed class EuriborService(
    MortgagesDbContext db,
    ICentralBankAdapter centralBank,
    IEuriborPublisher publisher,
    MortgageAudit mortgageAudit,
    IAuditLog audit,
    IClock clock) : IEuriborService
{
    internal const decimal MaxEuribor = 0.20m;
    internal const int HistoryLength = 20;
    internal const string EuriborSetAuditAction = "EURIBOR_SET";

    public async Task<EuriborOverview> GetAsync(CancellationToken cancellationToken)
    {
        var history = await db.EuriborRates.AsNoTracking()
            .OrderByDescending(r => r.EffectiveAt)
            .ThenByDescending(r => r.Id)
            .Take(HistoryLength)
            .ToListAsync(cancellationToken);

        return new EuriborOverview
        {
            Current = await centralBank.GetCurrentEuriborAsync(cancellationToken),
            IsDefault = history.Count == 0,
            History = history.ConvertAll(r => new EuriborHistoryItem { Rate = r.Rate, EffectiveAt = r.EffectiveAt, SetBy = r.SetBy }),
        };
    }

    public async Task<EuriborUpdateResult> SetAsync(SetEuriborRequest request, string setBy, CancellationToken cancellationToken)
    {
        if (request.Rate is not { } rate || rate < 0 || rate > MaxEuribor || rate != Math.Round(rate, 6))
        {
            throw new MortgageValidationException(new Dictionary<string, string[]>
            {
                ["rate"] = [$"A fraction from 0 to {MaxEuribor} with at most 6 decimals, e.g. 0.0375 for 3.75 %."],
            });
        }

        var now = clock.UtcNow;
        var row = new EuriborRate { Rate = rate, EffectiveAt = now, SetBy = setBy };
        db.EuriborRates.Add(row);
        var changes = await publisher.NotifyObserversAsync(rate, cancellationToken);
        await db.SaveOrConflictAsync(cancellationToken);

        await audit.LogAsync(null, EuriborSetAuditAction, "Euribor", row.Id.ToString(),
            JsonSerializer.Serialize(new { rate, setBy, mortgagesUpdated = changes.Count }), cancellationToken);
        foreach (var (mortgage, change) in changes)
        {
            await mortgageAudit.EventAsync(mortgage, MortgageAudit.RateChanged, new
            {
                change.OldEuribor, change.NewEuribor, change.OldRate, change.NewRate, change.OldPayment, change.NewPayment,
            }, cancellationToken);
        }

        return new EuriborUpdateResult { Rate = rate, EffectiveAt = now, MortgagesUpdated = changes.Count };
    }
}
