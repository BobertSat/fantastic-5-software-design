using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Euribor;

/// <summary>Spec Fig. 1 / Fig. 7 <c>CentralBankAdapter.getCurrentEuribor()</c>.</summary>
public interface ICentralBankAdapter
{
    /// <summary>Current Euribor as a fraction (0.0275 = 2.75 %).</summary>
    Task<decimal> GetCurrentEuriborAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Mock central bank (ADR-M011): the latest value set through <c>PUT /api/admin/euribor</c>, stored in
/// <c>mortgages.euribor_rates</c>; <c>Mortgages:DefaultEuribor</c> until one has been set.
/// </summary>
internal sealed class CentralBankAdapter(MortgagesDbContext db, IOptions<MortgageOptions> options) : ICentralBankAdapter
{
    public async Task<decimal> GetCurrentEuriborAsync(CancellationToken cancellationToken)
    {
        var latest = await db.EuriborRates.AsNoTracking()
            .OrderByDescending(r => r.EffectiveAt)
            .ThenByDescending(r => r.Id)
            .Select(r => (decimal?)r.Rate)
            .FirstOrDefaultAsync(cancellationToken);

        return latest ?? options.Value.DefaultEuribor;
    }
}

/// <summary>Used when the API runs without a database: always <c>Mortgages:DefaultEuribor</c>.</summary>
internal sealed class ConfiguredCentralBankAdapter(IOptions<MortgageOptions> options) : ICentralBankAdapter
{
    public Task<decimal> GetCurrentEuriborAsync(CancellationToken cancellationToken) =>
        Task.FromResult(options.Value.DefaultEuribor);
}
