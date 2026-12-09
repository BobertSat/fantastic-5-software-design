using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Tests.Domain;

/// <summary>Early repayment on the aggregate (ADR-M021). Expected values come from the Python oracle.</summary>
public sealed class EarlyRepaymentDomainTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 6);
    private static readonly DateOnly Due1 = new(2027, 1, 6);

    private static Mortgage Active(RateType rateType = RateType.Fixed)
    {
        var m = Mortgage.Submit(Guid.NewGuid(),
            new MortgageApplicationData(Guid.NewGuid(), 250_000m, 50_000m, 200_000m, 300, MortgagePurpose.Primary, 10_000m, 0m, "doc", true),
            new StateChange(T0, "test"));
        m.Approve(new StateChange(T0, "test"));
        m.SelectRate(new RateSelection(rateType, 0.0365m, rateType == RateType.Variable ? 0.009m : null, 1_017.41m), T0);
        m.Sign(new StateChange(T0, "test"));
        m.StartRepayment(AmortizationCalculator.Schedule(200_000m, 0.0365m, 300, Due1), T0);
        m.IsSubscribedToEuribor = rateType == RateType.Variable;
        m.DequeueNewTransitions();
        return m;
    }

    private static EarlyRepayment Repay(Mortgage m, decimal amount, EarlyRepaymentMode mode, DateOnly today)
    {
        var plan = EarlyRepaymentCalculator.Plan(m.FutureForEarlyRepayment(amount, today), amount, mode)!;
        return m.ApplyEarlyRepayment(amount, plan, new StateChange(T0, "user:test", "Repaid early"));
    }

    [Fact]
    public void FutureForEarlyRepayment_NothingPaid_IsTheWholeSchedule()
    {
        var future = Active().FutureForEarlyRepayment(1m, Today);

        Assert.Equal(new FutureSchedule(200_000m, 105_222.16m, 300, 1_017.41m, 0.0365m, Due1), future);
    }

    [Fact]
    public void FutureForEarlyRepayment_Delinquent_Throws409()
    {
        var m = Active();
        m.RecordMissed(m.UnpaidDueOn(Due1), T0);
        m.MarkOverdue(Due1, new StateChange(T0, "system"));

        var ex = Assert.Throws<InvalidMortgageStateException>(() => m.FutureForEarlyRepayment(1m, Due1));

        Assert.Equal(MortgageState.Delinquent, ex.State);
    }

    [Fact]
    public void FutureForEarlyRepayment_InstallmentDueToday_RefusesWithInstallmentsDue()
    {
        var ex = Assert.Throws<MortgageRuleViolationException>(() => Active().FutureForEarlyRepayment(1m, Due1));

        Assert.Equal("INSTALLMENTS_DUE", ex.Code);
    }

    [Fact]
    public void FutureForEarlyRepayment_MoreThanRemaining_RefusesWithAmountExceedsRemaining()
    {
        var ex = Assert.Throws<MortgageRuleViolationException>(() => Active().FutureForEarlyRepayment(200_000.01m, Today));

        Assert.Equal("AMOUNT_EXCEEDS_REMAINING", ex.Code);
    }

    [Fact]
    public void ApplyEarlyRepayment_ReduceTerm_RewritesAndShortensTheSchedule()
    {
        var m = Active();
        var firstIds = m.Installments.Take(277).Select(i => i.Id).ToList();

        var record = Repay(m, 10_000m, EarlyRepaymentMode.ReduceTerm, Today);

        Assert.Equal(277, m.Installments.Count);
        Assert.Equal(firstIds, m.Installments.Select(i => i.Id)); // rewritten in place, the tail removed
        Assert.Equal(Due1.AddMonths(276), m.Installments[^1].DueDate);
        Assert.Equal(190_000m, m.Installments.Sum(i => i.PrincipalPart));
        Assert.Equal((MortgageState.Active, 190_000m, 1_015.97m, 277, (DateOnly?)Due1),
            (m.State, m.RemainingPrincipal, m.MonthlyPayment!.Value, m.RemainingTermMonths, m.NextDueDate));
        Assert.Equal((10_000m, EarlyRepaymentMode.ReduceTerm, 1_017.41m, 1_015.97m, 300, 277, 13_799.90m, T0),
            (record.Amount, record.Mode, record.OldPayment, record.NewPayment, record.OldTermMonths, record.NewTermMonths, record.InterestSaved, record.At));
        Assert.Same(record, Assert.Single(m.EarlyRepayments));
        Assert.Empty(m.DequeueNewTransitions());
    }

    [Theory]
    [InlineData(EarlyRepaymentMode.ReduceTerm, 197, 1_014.32, 55_397.83)]
    [InlineData(EarlyRepaymentMode.ReducePayment, 300, 762.54, 26_207.67)]
    public void ApplyEarlyRepayment_AfterOnePaidInstallment_KeepsItAndRebuildsTheRest(EarlyRepaymentMode mode, int rows, decimal payment, decimal saved)
    {
        var m = Active();
        m.RecordPaid(m.UnpaidDueOn(Due1), T0);
        var paid = m.Installments[0];
        var paidAmount = paid.Amount;

        var record = Repay(m, 50_000m, mode, Due1.AddDays(1));

        Assert.Equal(rows, m.Installments.Count);
        Assert.Equal((InstallmentStatus.Paid, paidAmount), (paid.Status, paid.Amount));
        Assert.Equal((payment, saved, 299), (record.NewPayment, record.InterestSaved, record.OldTermMonths));
        Assert.Equal(149_590.92m, m.RemainingPrincipal);
        Assert.Equal(rows - 1, m.RemainingTermMonths);
        Assert.Equal(Due1.AddMonths(1), m.NextDueDate);
    }

    [Fact]
    public void ApplyEarlyRepayment_Partial_VariableStaysSubscribed()
    {
        var m = Active(RateType.Variable);

        Repay(m, 10_000m, EarlyRepaymentMode.ReducePayment, Today);

        Assert.True(m.IsSubscribedToEuribor);
        Assert.Equal(MortgageState.Active, m.State);
    }

    [Fact]
    public void ApplyEarlyRepayment_Everything_ClosesRepaidAndUnsubscribes()
    {
        var m = Active(RateType.Variable);

        var record = Repay(m, 200_000m, EarlyRepaymentMode.ReduceTerm, Today);

        Assert.Equal((MortgageState.Closed, ClosureReason.Repaid, false), (m.State, m.ClosureReason!.Value, m.IsSubscribedToEuribor));
        Assert.Empty(m.Installments);
        Assert.Equal((0m, 0, (DateOnly?)null), (m.RemainingPrincipal, m.RemainingTermMonths, m.NextDueDate));
        Assert.Equal(1_017.41m, m.MonthlyPayment); // the last agreed installment stays on record
        Assert.Equal((0m, 0, 105_222.16m), (record.NewPayment, record.NewTermMonths, record.InterestSaved));
        var transition = Assert.Single(m.DequeueNewTransitions());
        Assert.Equal((MortgageState.Active, MortgageState.Closed, "Repaid early"), (transition.FromState, transition.ToState, transition.Reason));
    }

    [Fact]
    public void ApplyEarlyRepayment_PlanLongerThanTheSchedule_Throws()
    {
        var m = Active();
        var tooLong = new EarlyRepaymentPlan(EarlyRepaymentMode.ReduceTerm,
            AmortizationCalculator.Schedule(100_000m, 0.0365m, 301, Due1), 500m, 0m);

        Assert.Throws<InvalidOperationException>(() => m.ApplyEarlyRepayment(1m, tooLong, new StateChange(T0, "test")));
    }

    [Fact]
    public void ApplyEarlyRepayment_Closed_Throws409()
    {
        var m = Active();
        Repay(m, 200_000m, EarlyRepaymentMode.ReduceTerm, Today);

        Assert.Throws<InvalidMortgageStateException>(() =>
            m.ApplyEarlyRepayment(1m, new EarlyRepaymentPlan(EarlyRepaymentMode.ReduceTerm, [], 0m, 0m), new StateChange(T0, "test")));
    }
}
