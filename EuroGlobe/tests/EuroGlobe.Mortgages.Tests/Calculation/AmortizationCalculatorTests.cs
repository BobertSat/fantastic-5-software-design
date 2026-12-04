using EuroGlobe.Mortgages.Calculation;

namespace EuroGlobe.Mortgages.Tests.Calculation;

/// <summary>
/// Expected values were computed independently with Python's <c>decimal</c> (28 digits, ROUND_HALF_UP) using the
/// algorithm in ADR-M004, not by this code.
/// </summary>
public sealed class AmortizationCalculatorTests
{
    private static readonly DateOnly FirstDue = new(2026, 12, 28);

    [Theory]
    [InlineData(200_000, 0.0365, 300, 1_017.41)] // spec SCR-08 fixed example, corrected (ADR-M004)
    [InlineData(200_000, 0.0415, 300, 1_072.31)] // variable: Euribor 2.75 % + 1.40 %
    [InlineData(200_000, 0.0615, 300, 1_307.00)] // +200 bps stress rate
    [InlineData(10_000, 0.05, 60, 188.71)]
    [InlineData(10_000, 0.0365, 1, 10_030.42)]   // one month: principal + one month of interest
    [InlineData(1_000, 0, 3, 333.33)]            // zero rate: P / n
    public void MonthlyPayment_MatchesOracle(double principal, double rate, int months, double expected)
    {
        Assert.Equal((decimal)expected, AmortizationCalculator.MonthlyPayment((decimal)principal, (decimal)rate, months));
    }

    [Theory]
    [InlineData(200_000, 0.0365, 300, 105_222.16, 1_016.57)]
    [InlineData(200_000, 0.0415, 300, 121_692.17, 1_071.48)]
    [InlineData(200_000, 0.0615, 300, 192_102.38, 1_309.38)]
    [InlineData(10_000, 0.05, 60, 1_322.74, 188.85)]
    [InlineData(10_000, 0.0365, 1, 30.42, 10_030.42)]
    [InlineData(1_000, 0, 3, 0, 333.34)]
    public void Schedule_MatchesOracleAndRepaysExactlyThePrincipal(double principal, double rate, int months, double totalInterest, double lastAmount)
    {
        var p = (decimal)principal;
        var payment = AmortizationCalculator.MonthlyPayment(p, (decimal)rate, months);

        var schedule = AmortizationCalculator.Schedule(p, (decimal)rate, months, FirstDue);

        Assert.Equal(months, schedule.Count);
        Assert.Equal(Enumerable.Range(1, months), schedule.Select(l => l.Seq));
        Assert.Equal(p, schedule.Sum(l => l.PrincipalPart));
        Assert.Equal(0m, schedule[^1].RemainingPrincipal);
        Assert.Equal((decimal)totalInterest, schedule.Sum(l => l.InterestPart));
        Assert.Equal((decimal)lastAmount, schedule[^1].Amount);
        Assert.All(schedule, l => Assert.Equal(l.PrincipalPart + l.InterestPart, l.Amount));
        Assert.All(schedule.SkipLast(1), l => Assert.Equal(payment, l.Amount));
        Assert.All(schedule, l => Assert.Equal(AmortizationCalculator.RoundMoney(l.InterestPart), l.InterestPart));
    }

    [Fact]
    public void Schedule_FirstMonth_SplitsInterestAndPrincipal()
    {
        var first = AmortizationCalculator.Schedule(200_000m, 0.0365m, 300, FirstDue)[0];

        Assert.Equal(608.33m, first.InterestPart);   // 200,000 × 0.0365 / 12, rounded
        Assert.Equal(409.08m, first.PrincipalPart);  // 1,017.41 − 608.33
        Assert.Equal(199_590.92m, first.RemainingPrincipal);
    }

    [Fact]
    public void Schedule_DueDates_AreMonthlyFromTheFirstDueDate()
    {
        var schedule = AmortizationCalculator.Schedule(10_000m, 0.05m, 14, FirstDue);

        Assert.Equal(FirstDue, schedule[0].DueDate);
        Assert.Equal(new DateOnly(2027, 1, 28), schedule[1].DueDate);
        Assert.Equal(new DateOnly(2027, 2, 28), schedule[2].DueDate);
        Assert.Equal(new DateOnly(2028, 1, 28), schedule[13].DueDate);
    }

    [Fact]
    public void Schedule_EndOfMonthStart_DoesNotDriftAfterShortMonths()
    {
        var schedule = AmortizationCalculator.Schedule(10_000m, 0.05m, 3, new DateOnly(2027, 1, 31));

        Assert.Equal([new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31)], schedule.Select(l => l.DueDate));
    }

    [Theory]
    [InlineData(0, 0.03, 12)]
    [InlineData(-1, 0.03, 12)]
    [InlineData(1000, -0.01, 12)]
    [InlineData(1000, 0.03, 0)]
    public void MonthlyPayment_InvalidInput_Throws(double principal, double rate, int months)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AmortizationCalculator.MonthlyPayment((decimal)principal, (decimal)rate, months));
    }

    [Theory]
    [InlineData(0.125, 0.13)]
    [InlineData(2.345, 2.35)]
    [InlineData(2.344, 2.34)]
    [InlineData(1_017.405, 1_017.41)]
    public void RoundMoney_MidpointRoundsAwayFromZero(double value, double expected)
    {
        Assert.Equal((decimal)expected, AmortizationCalculator.RoundMoney((decimal)value));
    }

    // --- Early repayment math (SCR-10), used by Phase 10 ---

    [Fact]
    public void ReducePayment_SameTermLowerPrincipal_GivesLowerInstallment()
    {
        // After a 10,000 early repayment on the 200,000 / 4.15 % / 300-month loan.
        Assert.Equal(1_018.69m, AmortizationCalculator.MonthlyPayment(190_000m, 0.0415m, 300));
    }

    [Theory]
    [InlineData(190_000, 0.0415, 1_072.31, 275)]   // reduce term: keep the old installment
    [InlineData(200_000, 0.0415, 1_072.31, 300)]   // nothing repaid: same term
    [InlineData(100_000, 0, 1_000, 100)]           // zero rate, exact division
    [InlineData(100_000, 0, 999.99, 101)]          // zero rate, one cent short
    [InlineData(10_000, 0.0365, 20_000, 1)]        // payment covers everything
    public void TermForPayment_MatchesOracle(double principal, double rate, double payment, int expected)
    {
        Assert.Equal(expected, AmortizationCalculator.TermForPayment((decimal)principal, (decimal)rate, (decimal)payment));
    }

    [Theory]
    [InlineData(190_000, 0.0415, 1_072.31)]
    [InlineData(150_000, 0.0365, 1_017.41)]
    [InlineData(5_000, 0.05, 188.71)]
    [InlineData(199_999.99, 0.0615, 1_307.00)]
    public void TermForPayment_ReturnsShortestTermThatFitsThePayment(double principal, double rate, double payment)
    {
        var (p, r, m) = ((decimal)principal, (decimal)rate, (decimal)payment);

        var term = AmortizationCalculator.TermForPayment(p, r, m);

        Assert.True(AmortizationCalculator.MonthlyPayment(p, r, term) <= m);
        Assert.True(term == 1 || AmortizationCalculator.MonthlyPayment(p, r, term - 1) > m);
    }

    [Theory]
    [InlineData(691.67)] // exactly the first month's interest on 200,000 at 4.15 %
    [InlineData(500)]
    public void TermForPayment_PaymentDoesNotCoverInterest_Throws(double payment)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AmortizationCalculator.TermForPayment(200_000m, 0.0415m, (decimal)payment));
    }
}
