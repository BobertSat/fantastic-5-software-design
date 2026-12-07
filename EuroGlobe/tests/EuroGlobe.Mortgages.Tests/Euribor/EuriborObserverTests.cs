using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Euribor;
using EuroGlobe.Mortgages.Tests.Fakes;

namespace EuroGlobe.Mortgages.Tests.Euribor;

/// <summary>
/// Observer recalculation (spec §6.2, Fig. 7; ADR-M011/M012). Expected values computed independently in Python's decimal.
/// </summary>
public sealed class EuriborObserverTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly FirstDue = new(2027, 1, 6);

    /// <summary>An Active mortgage signed at the given rate, with its schedule, subscribed if variable.</summary>
    private static Mortgage Active(RateType type = RateType.Variable, decimal annualRate = 0.0415m, decimal? margin = 0.014m, decimal principal = 200_000m)
    {
        var m = Mortgage.Submit(Guid.NewGuid(),
            new MortgageApplicationData(Guid.NewGuid(), principal * 1.25m, principal * 0.25m, principal, 300, MortgagePurpose.Primary, 10_000m, 0m, "doc", true),
            new StateChange(T0, "test"));
        m.Approve(new StateChange(T0, "test"));
        m.SelectRate(new RateSelection(type, annualRate, margin, AmortizationCalculator.MonthlyPayment(principal, annualRate, 300)), T0);
        m.Sign(new StateChange(T0, "test"));
        m.StartRepayment(AmortizationCalculator.Schedule(principal, annualRate, 300, FirstDue), T0);
        m.IsSubscribedToEuribor = type == RateType.Variable;
        return m;
    }

    [Fact]
    public void ApplyNewEuribor_AllScheduled_RecalculatesOverTheRemainingTerm()
    {
        var m = Active();

        var change = m.ApplyNewEuribor(0.0375m, T0.AddDays(1));

        Assert.NotNull(change);
        Assert.Equal((0.0275m, 0.0375m, 0.0415m, 0.0515m, 1_072.31m, 1_186.73m),
            (change.OldEuribor, change.NewEuribor, change.OldRate, change.NewRate, change.OldPayment, change.NewPayment));
        Assert.Equal((0.0515m, 1_186.73m), (m.AnnualRate!.Value, m.MonthlyPayment!.Value));
        Assert.Equal(300, m.Installments.Count(i => i.Status == InstallmentStatus.Scheduled));
        Assert.Equal(1_186.73m, m.Installments.Single(i => i.Seq == 1).Amount);
        Assert.Equal(200_000m, m.Installments.Sum(i => i.PrincipalPart));
        Assert.Same(change, Assert.Single(m.RateChanges));
        Assert.Equal(T0.AddDays(1), m.UpdatedAt);
    }

    [Fact]
    public void ApplyNewEuribor_PaidAndOverdueRows_KeepTheirAmounts()
    {
        var m = Active();
        var paid = m.Installments.Single(i => i.Seq == 1);
        var overdue = m.Installments.Single(i => i.Seq == 2);
        paid.Status = InstallmentStatus.Paid;
        overdue.Status = InstallmentStatus.Overdue;

        m.ApplyNewEuribor(0.0375m, T0);

        Assert.Equal((380.64m, 691.67m), (paid.PrincipalPart, paid.InterestPart));
        Assert.Equal((381.96m, 1_072.31m), (overdue.PrincipalPart, overdue.Amount));
        var third = m.Installments.Single(i => i.Seq == 3);
        Assert.Equal((331.04m, 855.06m, 1_186.10m), (third.PrincipalPart, third.InterestPart, third.Amount)); // 199,237.40 over 298 months
        Assert.Equal(1_188.39m, m.Installments.Single(i => i.Seq == 300).Amount);
        Assert.Equal(1_186.10m, m.MonthlyPayment);
        Assert.Equal(200_000m, m.Installments.Sum(i => i.PrincipalPart));
        Assert.Equal(FirstDue.AddMonths(2), third.DueDate);
    }

    [Fact]
    public void ApplyNewEuribor_EuriborZero_StillUsesTheMargin()
    {
        var m = Active();

        m.ApplyNewEuribor(0m, T0);

        Assert.Equal((0.014m, 790.51m), (m.AnnualRate!.Value, m.MonthlyPayment!.Value));
    }

    [Fact]
    public void ApplyNewEuribor_ZeroMarginAndZeroEuribor_RepaysPrincipalOnly()
    {
        var m = Active(annualRate: 0.0275m, margin: 0m);

        m.ApplyNewEuribor(0m, T0);

        Assert.Equal(666.67m, m.MonthlyPayment); // 200,000 / 300
        Assert.Equal(0m, m.Installments.Sum(i => i.InterestPart));
        Assert.Equal(200_000m, m.Installments.Sum(i => i.PrincipalPart));
    }

    [Fact]
    public void ApplyNewEuribor_Delinquent_IsAlsoUpdated()
    {
        var m = Active();
        m.MarkOverdue(FirstDue, new StateChange(T0, "test"));

        Assert.NotNull(m.ApplyNewEuribor(0.0375m, T0));
    }

    private static Mortgage UnaffectedMortgage(string kind)
    {
        switch (kind)
        {
            case "fixed rate":
                return Active(RateType.Fixed, 0.0365m, null);
            case "not subscribed":
                var unsubscribed = Active();
                unsubscribed.IsSubscribedToEuribor = false;
                return unsubscribed;
            case "same rate":
                return Active(annualRate: 0.0375m + 0.014m);
            default: // closed
                var closed = Active();
                closed.CloseRepaid(new StateChange(T0, "test"));
                closed.IsSubscribedToEuribor = true;
                return closed;
        }
    }

    [Theory]
    [InlineData("fixed rate")]
    [InlineData("not subscribed")]
    [InlineData("same rate")]
    [InlineData("closed")]
    public void ApplyNewEuribor_NotAffected_ChangesNothing(string kind)
    {
        var m = UnaffectedMortgage(kind);
        var payment = m.MonthlyPayment;

        Assert.Null(m.ApplyNewEuribor(0.0375m, T0));
        Assert.Equal(payment, m.MonthlyPayment);
        Assert.Empty(m.RateChanges);
    }

    [Fact]
    public void ApplyNewEuribor_NothingLeftScheduled_UpdatesRateButKeepsPayment()
    {
        var m = Active();
        m.Installments.ForEach(i => i.Status = InstallmentStatus.Paid);

        var change = m.ApplyNewEuribor(0.0375m, T0);

        Assert.Equal((0.0515m, 1_072.31m), (m.AnnualRate!.Value, m.MonthlyPayment!.Value));
        Assert.Equal(change!.OldPayment, change.NewPayment);
    }

    [Fact]
    public void Observer_DelegatesToItsMortgage()
    {
        var m = Active();
        IVariableMortgageObserver observer = new VariableMortgageObserver(m, new FakeClock(T0));

        Assert.Equal(m.Id, observer.MortgageId);
        Assert.Equal(1_186.73m, observer.Update(0.0375m)!.NewPayment);
    }

    [Fact]
    public void Publisher_SubscribeAndUnsubscribe_SetThePersistedFlag()
    {
        var m = Active(RateType.Fixed, 0.0365m, null);
        var publisher = new EuriborPublisher(null!, new FakeClock(T0));

        publisher.Subscribe(m);
        Assert.True(m.IsSubscribedToEuribor);
        publisher.Unsubscribe(m);
        Assert.False(m.IsSubscribedToEuribor);
    }
}
