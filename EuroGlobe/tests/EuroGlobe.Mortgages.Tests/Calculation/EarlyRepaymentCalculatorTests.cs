using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Tests.Calculation;

/// <summary>
/// SCR-10's two options (ADR-M021). Expected values come from an independent Python <c>decimal</c> oracle using the
/// same rounding (half away from zero, last installment absorbs the rest), not from this code.
/// </summary>
public sealed class EarlyRepaymentCalculatorTests
{
    private static readonly DateOnly FirstDue = new(2027, 1, 6);

    // €200,000 over 300 months, nothing paid yet: interest is the sum of the whole schedule's interest.
    private static readonly FutureSchedule Fixed = new(200_000m, 105_222.16m, 300, 1_017.41m, 0.0365m, FirstDue);
    private static readonly FutureSchedule Variable = new(200_000m, 121_692.17m, 300, 1_072.31m, 0.0415m, FirstDue);

    public static TheoryData<string, EarlyRepaymentMode, int, decimal, decimal> TenThousandCases => new()
    {
        { "fixed", EarlyRepaymentMode.ReduceTerm, 277, 1_015.97m, 13_799.90m },
        { "fixed", EarlyRepaymentMode.ReducePayment, 300, 966.54m, 5_261.03m },
        { "variable", EarlyRepaymentMode.ReduceTerm, 275, 1_071.87m, 16_929.55m },
        { "variable", EarlyRepaymentMode.ReducePayment, 300, 1_018.69m, 6_083.49m },
    };

    [Theory]
    [MemberData(nameof(TenThousandCases))]
    public void Plan_TenThousand_MatchesOracle(string rate, EarlyRepaymentMode mode, int term, decimal payment, decimal saved)
    {
        var future = rate == "fixed" ? Fixed : Variable;

        var plan = EarlyRepaymentCalculator.Plan(future, 10_000m, mode)!;

        Assert.Equal((mode, term, payment, saved), (plan.Mode, plan.NewTermMonths, plan.NewPayment, plan.InterestSaved));
        Assert.Equal(190_000m, plan.Lines.Sum(l => l.PrincipalPart));
        Assert.Equal(FirstDue, plan.Lines[0].DueDate);
        Assert.Equal(FirstDue.AddMonths(term - 1), plan.LastDueDate);
        Assert.Equal(0m, plan.Lines[^1].RemainingPrincipal);
    }

    [Fact]
    public void Plan_ReduceTerm_InstallmentNeverAboveTheCurrentOne()
    {
        var plan = EarlyRepaymentCalculator.Plan(Fixed, 10_000m, EarlyRepaymentMode.ReduceTerm)!;

        Assert.True(plan.NewPayment <= Fixed.Payment);
        Assert.True(AmortizationCalculator.MonthlyPayment(190_000m, Fixed.AnnualRate, plan.NewTermMonths - 1) > Fixed.Payment);
    }

    [Theory]
    [InlineData(EarlyRepaymentMode.ReduceTerm)]
    [InlineData(EarlyRepaymentMode.ReducePayment)]
    public void Plan_EverythingRepaid_NoInstallmentsAndAllInterestSaved(EarlyRepaymentMode mode)
    {
        var plan = EarlyRepaymentCalculator.Plan(Fixed, 200_000m, mode)!;

        Assert.Equal((0, 0m, 105_222.16m, (DateOnly?)null), (plan.NewTermMonths, plan.NewPayment, plan.InterestSaved, plan.LastDueDate));
    }

    [Fact]
    public void Plan_OneCentLeft_ReduceTermIsOneInstallmentAndReducePaymentIsImpossible()
    {
        var reduceTerm = EarlyRepaymentCalculator.Plan(Variable, 199_999.99m, EarlyRepaymentMode.ReduceTerm)!;
        var reducePayment = EarlyRepaymentCalculator.Plan(Variable, 199_999.99m, EarlyRepaymentMode.ReducePayment);

        Assert.Equal((1, 0.01m, 121_692.17m), (reduceTerm.NewTermMonths, reduceTerm.NewPayment, reduceTerm.InterestSaved));
        Assert.Null(reducePayment); // 0.01 EUR over 300 months rounds to 0.00 a month
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(200_000.01)]
    public void Plan_AmountOutOfRange_Throws(decimal amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EarlyRepaymentCalculator.Plan(Fixed, amount, EarlyRepaymentMode.ReduceTerm));
}
