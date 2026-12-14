using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Leasing.Application;

/// <summary>The SCR-05 leasing card for member 5's dashboard (ADR-L007), in one query.</summary>
internal sealed class LeasingSummaryService(LeasingDbContext db) : ILeasingSummaryService
{
    public async Task<IReadOnlyList<LeasingSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var rows = await db.Contracts.AsNoTracking()
            .Where(c => c.UserId == userId && c.State == LeasingState.Active)
            .Join(db.Vehicles, c => c.VehicleId, v => v.Id, (c, v) => new
            {
                c.Id,
                v.Model,
                c.State,
                c.MonthlyFee,
                c.NextBillingDate,
                c.CreatedAt,
            })
            .OrderBy(r => r.NextBillingDate)
            .ThenBy(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new LeasingSummary(r.Id, r.Model, r.State.ToString(), r.MonthlyFee, r.NextBillingDate))
            .ToList();
    }
}
