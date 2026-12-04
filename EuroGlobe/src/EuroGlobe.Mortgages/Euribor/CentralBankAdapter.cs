using Microsoft.Extensions.Options;

namespace EuroGlobe.Mortgages.Euribor;

/// <summary>Spec Fig. 1 / Fig. 7 <c>CentralBankAdapter.getCurrentEuribor()</c>.</summary>
public interface ICentralBankAdapter
{
    /// <summary>Current Euribor as a fraction (0.0275 = 2.75 %).</summary>
    Task<decimal> GetCurrentEuriborAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Mock central bank: returns the configured <c>Mortgages:DefaultEuribor</c>. Phase 8 makes Euribor settable
/// (admin endpoint, stored in <c>mortgages.euribor_rates</c>) and this adapter reads the latest value.
/// </summary>
internal sealed class CentralBankAdapter(IOptions<MortgageOptions> options) : ICentralBankAdapter
{
    public Task<decimal> GetCurrentEuriborAsync(CancellationToken cancellationToken) =>
        Task.FromResult(options.Value.DefaultEuribor);
}
