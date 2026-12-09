using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Mortgages.Application;

/// <summary>The SCR-05 mortgage card for member 5's dashboard (ADR-M022), in one query.</summary>
internal sealed class MortgageSummaryService(MortgagesDbContext db) : IMortgageSummaryService
{
    public async Task<IReadOnlyList<MortgageSummary>> GetSummariesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var rows = await db.Mortgages.AsNoTracking()
            .Where(m => m.UserId == userId
                && (m.State == MortgageState.Approved || m.State == MortgageState.Active || m.State == MortgageState.Delinquent))
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => new
            {
                m.Id,
                m.State,
                m.RateType,
                m.AnnualRate,
                m.PrincipalAmount,
                m.RemainingPrincipal,
                m.MonthlyPayment,
                m.RemainingTermMonths,
                Next = m.Installments
                    .Where(i => i.Status != InstallmentStatus.Paid)
                    .OrderBy(i => i.Seq)
                    .Select(i => new { i.DueDate, i.Amount })
                    .FirstOrDefault(),
                Overdue = m.Installments.Where(i => i.Status == InstallmentStatus.Overdue).Sum(i => i.Amount),
            })
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(r => r.State switch
            {
                MortgageState.Delinquent => 0,
                MortgageState.Active => 1,
                _ => 2,
            })
            .Select(r => new MortgageSummary(
                r.Id,
                r.State.ToString(),
                r.RateType?.ToString(),
                r.AnnualRate,
                r.PrincipalAmount,
                r.RemainingPrincipal,
                r.MonthlyPayment,
                r.RemainingTermMonths,
                r.Next?.DueDate,
                r.Next?.Amount,
                r.Overdue))
            .ToList();
    }
}
