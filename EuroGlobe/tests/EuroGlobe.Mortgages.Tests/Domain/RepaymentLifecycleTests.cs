using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Tests.Domain;

/// <summary>The rules after a repayment attempt (ADR-M009, ADR-M010), with non-default settings.</summary>
public sealed class RepaymentLifecycleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Due1 = new(2027, 1, 6);

    private static Mortgage Active()
    {
        var m = Mortgage.Submit(Guid.NewGuid(),
            new MortgageApplicationData(Guid.NewGuid(), 250_000m, 50_000m, 200_000m, 300, MortgagePurpose.Primary, 10_000m, 0m, "doc", true),
            new StateChange(T0, "test"));
        m.Approve(new StateChange(T0, "test"));
        m.SelectRate(new RateSelection(RateType.Fixed, 0.0365m, null, 1_017.41m), T0);
        m.Sign(new StateChange(T0, "test"));
        m.StartRepayment(AmortizationCalculator.Schedule(200_000m, 0.0365m, 300, Due1), T0);
        m.DequeueNewTransitions();
        return m;
    }

    [Theory]
    [InlineData(2, MortgageState.Active)]      // inside a 3-day grace period
    [InlineData(3, MortgageState.Delinquent)]  // on its last day
    public void Apply_WithGraceDays_DelinquentOnlyAfterGrace(int daysLate, MortgageState expected)
    {
        var m = Active();
        m.RecordMissed(m.UnpaidDueOn(Due1), T0);

        RepaymentLifecycle.Apply(m, Due1.AddDays(daysLate), T0, new MortgageOptions { DelinquencyGraceDays = 3 }, StateChange.SystemActor);

        Assert.Equal(expected, m.State);
        Assert.Equal(expected == MortgageState.Delinquent ? Due1.AddDays(3) : null, m.DelinquentSince);
    }

    [Fact]
    public void Apply_ShorterTerminationLimit_IsUsed()
    {
        var m = Active();
        m.RecordMissed(m.UnpaidDueOn(Due1), T0);
        var options = new MortgageOptions { TerminationAfterDelinquentDays = 10 };
        RepaymentLifecycle.Apply(m, Due1, T0, options, StateChange.SystemActor);

        RepaymentLifecycle.Apply(m, Due1.AddDays(11), T0, options, StateChange.SystemActor);

        Assert.Equal((MortgageState.Closed, ClosureReason.Terminated), (m.State, m.ClosureReason!.Value));
    }

    [Fact]
    public void Apply_NothingOverdueAndBalanceLeft_ChangesNothing()
    {
        var m = Active();

        RepaymentLifecycle.Apply(m, Due1, T0, new MortgageOptions(), StateChange.SystemActor);

        Assert.Equal(MortgageState.Active, m.State);
        Assert.Empty(m.DequeueNewTransitions());
    }

    [Fact]
    public void RecordPaid_AlreadyPaid_IsRefused()
    {
        var m = Active();
        var first = m.UnpaidDueOn(Due1);
        m.RecordPaid(first, T0);

        Assert.Throws<InvalidOperationException>(() => m.RecordPaid(first, T0));
    }

    [Fact]
    public void RecordPaid_OutsideActiveOrDelinquent_IsRefused()
    {
        var m = Active();
        m.CloseRepaid(new StateChange(T0, "test"));

        Assert.Throws<InvalidMortgageStateException>(() => m.RecordPaid(m.UnpaidDueOn(Due1), T0));
    }
}
