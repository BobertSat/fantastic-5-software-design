using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Calculation;

/// <summary>Strategy pattern from spec §6.1 / Fig. 6: interchangeable ways to price a mortgage.</summary>
internal interface IInterestCalculationStrategy
{
    RateType Type { get; }

    /// <summary>Annual rate as a fraction (0.0415 = 4.15 %).</summary>
    decimal GetAnnualRate();

    decimal CalculateMonthlyPayment(decimal principal, int termMonths);

    /// <summary>Fig. 6 <c>calculateInterest(principal, term)</c>: total interest paid over the term.</summary>
    decimal CalculateInterest(decimal principal, int termMonths);
}

/// <summary>The annuity math shared by both strategies; they differ only in where the rate comes from.</summary>
internal abstract class AnnuityStrategy : IInterestCalculationStrategy
{
    public abstract RateType Type { get; }

    public abstract decimal GetAnnualRate();

    public decimal CalculateMonthlyPayment(decimal principal, int termMonths) =>
        AmortizationCalculator.MonthlyPayment(principal, GetAnnualRate(), termMonths);

    public decimal CalculateInterest(decimal principal, int termMonths) =>
        AmortizationCalculator.Schedule(principal, GetAnnualRate(), termMonths, DateOnly.MinValue).Sum(line => line.InterestPart);
}

/// <summary>One rate for the whole term (ADR-M008).</summary>
internal sealed class FixedRateStrategy(decimal annualRate) : AnnuityStrategy
{
    public override RateType Type => RateType.Fixed;

    public override decimal GetAnnualRate() => annualRate;
}

/// <summary>Euribor + margin (ADR-M004); recalculated when Euribor changes (Observer, Phase 8).</summary>
internal sealed class VariableRateStrategy(decimal euribor, decimal margin) : AnnuityStrategy
{
    public decimal Euribor { get; } = euribor;

    public decimal Margin { get; } = margin;

    public override RateType Type => RateType.Variable;

    public override decimal GetAnnualRate() => Euribor + Margin;
}
