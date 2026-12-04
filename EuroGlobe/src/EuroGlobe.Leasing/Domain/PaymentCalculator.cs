using EuroGlobe.Leasing.Domain.Insurance;

namespace EuroGlobe.Leasing.Domain;

/// <summary>The monthly fee formula (ADR-L002). Pure: no state, no clock, no I/O.</summary>
internal sealed class PaymentCalculator(LeasingOptions options)
{
    public decimal ResidualPercent(int termMonths, int annualKm)
    {
        if (!options.ResidualPercentByTerm.TryGetValue(termMonths, out var percent))
        {
            throw new ArgumentOutOfRangeException(nameof(termMonths), termMonths, "No residual value is configured for this term.");
        }

        // A started step counts as a whole one: 16,000 km a year wears the car like 20,000.
        var extraKm = annualKm - options.BaseAnnualKm;
        var steps = extraKm <= 0 ? 0 : (extraKm + options.MileageStepKm - 1) / options.MileageStepKm;
        return percent - steps * options.ResidualReductionPercentPerStep;
    }

    public decimal ResidualValue(decimal vehiclePrice, int termMonths, int annualKm)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(vehiclePrice);

        // Rounded to cents first, because the residual is stored and shown as an amount of money.
        return Round(vehiclePrice * ResidualPercent(termMonths, annualKm) / 100m);
    }

    public decimal MonthlyFee(decimal vehiclePrice, decimal downPayment, int termMonths, int annualKm, IInsurancePackage insurance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(downPayment);
        ArgumentNullException.ThrowIfNull(insurance);

        var residual = ResidualValue(vehiclePrice, termMonths, annualKm);
        var financed = vehiclePrice - downPayment;
        var depreciation = (financed - residual) / termMonths;
        var finance = (financed + residual) * options.MoneyFactor;
        return Round(depreciation + finance + insurance.MonthlyPrice());
    }

    private static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
