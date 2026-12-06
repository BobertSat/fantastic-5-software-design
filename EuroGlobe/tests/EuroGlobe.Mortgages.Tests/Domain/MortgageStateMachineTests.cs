using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Domain.States;

namespace EuroGlobe.Mortgages.Tests.Domain;

/// <summary>The full state × action matrix for the State pattern (spec §6.3, Fig. 8; ADR-M006).</summary>
public sealed class MortgageStateMachineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly RateSelection Variable = new(RateType.Variable, 0.0415m, 0.014m, 1_072.31m);

    public enum Action
    {
        Approve,
        Reject,
        SelectRate,
        Sign,
        MarkOverdue,
        Regularize,
        RepayEarly,
        CloseRepaid,
        Terminate,
        PayInstallments,
    }

    private static MortgageApplicationData Application() =>
        new(Guid.NewGuid(), 250_000m, 50_000m, 200_000m, 300, MortgagePurpose.Primary, 4_800m, 250m, "doc-1", true);

    private static StateChange At(int minutes, string actor = StateChange.SystemActor, string? reason = null) =>
        new(T0.AddMinutes(minutes), actor, reason);

    /// <summary>Builds a mortgage in <paramref name="state"/> through the real lifecycle.</summary>
    private static Mortgage In(MortgageState state)
    {
        var m = Mortgage.Submit(User, Application(), At(0, StateChange.UserActor(User)));
        switch (state)
        {
            case MortgageState.UnderReview:
                break;
            case MortgageState.Rejected:
                m.Reject(["DTI too high"], At(1));
                break;
            default:
                m.Approve(At(1));
                if (state == MortgageState.Approved)
                {
                    m.SelectRate(Variable, T0.AddMinutes(2));
                    break;
                }

                m.SelectRate(Variable, T0.AddMinutes(2));
                m.Sign(At(3, StateChange.UserActor(User)));
                if (state == MortgageState.Delinquent)
                {
                    m.MarkOverdue(new DateOnly(2026, 12, 30), At(4));
                }
                else if (state == MortgageState.Closed)
                {
                    m.CloseRepaid(At(4));
                }

                break;
        }

        m.DequeueNewTransitions();
        return m;
    }

    private static void Do(Mortgage m, Action action, StateChange change)
    {
        switch (action)
        {
            case Action.Approve: m.Approve(change); break;
            case Action.Reject: m.Reject(["reason"], change); break;
            case Action.SelectRate: m.SelectRate(Variable, change.At); break;
            case Action.Sign: m.Sign(change); break;
            case Action.MarkOverdue: m.MarkOverdue(new DateOnly(2027, 1, 1), change); break;
            case Action.Regularize: m.Regularize(change); break;
            case Action.RepayEarly: m.EnsureCanRepayEarly(); break;
            case Action.CloseRepaid: m.CloseRepaid(change); break;
            case Action.Terminate: m.Terminate(change); break;
            case Action.PayInstallments: m.EnsureCanPayInstallments(); break;
            default: throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    /// <summary>The allowed cells of the matrix and the state each one leads to; every other cell is a 409.</summary>
    private static readonly Dictionary<(MortgageState, Action), MortgageState> Allowed = new()
    {
        [(MortgageState.UnderReview, Action.Approve)] = MortgageState.Approved,
        [(MortgageState.UnderReview, Action.Reject)] = MortgageState.Rejected,
        [(MortgageState.Approved, Action.SelectRate)] = MortgageState.Approved,
        [(MortgageState.Approved, Action.Sign)] = MortgageState.Active,
        [(MortgageState.Active, Action.MarkOverdue)] = MortgageState.Delinquent,
        [(MortgageState.Active, Action.RepayEarly)] = MortgageState.Active,
        [(MortgageState.Active, Action.CloseRepaid)] = MortgageState.Closed,
        [(MortgageState.Delinquent, Action.Regularize)] = MortgageState.Active,
        [(MortgageState.Delinquent, Action.Terminate)] = MortgageState.Closed,
        [(MortgageState.Active, Action.PayInstallments)] = MortgageState.Active,
        [(MortgageState.Delinquent, Action.PayInstallments)] = MortgageState.Delinquent,
    };

    public static TheoryData<MortgageState, Action> Matrix()
    {
        var data = new TheoryData<MortgageState, Action>();
        foreach (var state in Enum.GetValues<MortgageState>())
        {
            foreach (var action in Enum.GetValues<Action>())
            {
                data.Add(state, action);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Action_InEachState_IsAllowedOnlyWhereFig8AllowsIt(MortgageState state, Action action)
    {
        var mortgage = In(state);
        var change = At(10, "actor:test", "because");

        if (Allowed.TryGetValue((state, action), out var expected))
        {
            Do(mortgage, action, change);

            Assert.Equal(expected, mortgage.State);
            var transitions = mortgage.DequeueNewTransitions();
            if (expected == state)
            {
                Assert.Empty(transitions);
            }
            else
            {
                var transition = Assert.Single(transitions);
                Assert.Equal((state, expected, "actor:test", "because", change.At),
                    (transition.FromState!.Value, transition.ToState, transition.Actor, transition.Reason, transition.At));
                Assert.Equal(mortgage.Id, transition.MortgageId);
            }
        }
        else
        {
            var ex = Assert.Throws<InvalidMortgageStateException>(() => Do(mortgage, action, change));

            Assert.Equal(state, ex.State);
            Assert.Equal(state, mortgage.State);
            Assert.Empty(mortgage.DequeueNewTransitions());
        }
    }

    [Fact]
    public void Submit_CreatesUnderReviewApplicationWithItsFirstTransition()
    {
        var data = Application();

        var m = Mortgage.Submit(User, data, At(0, StateChange.UserActor(User)));

        Assert.Equal(MortgageState.UnderReview, m.State);
        Assert.Equal((User, data.AccountId, 200_000m, 300, 200_000m, 300), (m.UserId, m.AccountId, m.PrincipalAmount, m.TermMonths, m.RemainingPrincipal, m.RemainingTermMonths));
        Assert.Equal((250_000m, 50_000m, MortgagePurpose.Primary, 4_800m, 250m, "doc-1", true),
            (m.PropertyValue, m.DownPayment, m.Purpose, m.NetMonthlyIncome, m.ExistingMonthlyDebt, m.IncomeProofDocumentRef, m.CreditCheckConsent));
        Assert.Equal((T0, T0), (m.CreatedAt, m.UpdatedAt));
        var first = Assert.Single(m.DequeueNewTransitions());
        Assert.Null(first.FromState);
        Assert.Equal((MortgageState.UnderReview, $"user:{User}"), (first.ToState, first.Actor));
        Assert.Single(m.StateTransitions);
    }

    [Fact]
    public void Reject_StoresTheReasons()
    {
        var m = In(MortgageState.UnderReview);

        m.Reject(["DTI 41 % is above the 35 % limit.", "Credit score 450 is below 600."], At(1));

        Assert.Equal(MortgageState.Rejected, m.State);
        Assert.Equal(2, m.RejectionReasons.Count);
    }

    [Fact]
    public void SelectRate_AgainInApproved_ReplacesTheChoiceWithoutTransition()
    {
        var m = In(MortgageState.Approved);

        m.SelectRate(new RateSelection(RateType.Fixed, 0.0365m, null, 1_017.41m), T0.AddMinutes(20));

        Assert.Equal((RateType.Fixed, 0.0365m, (decimal?)null, 1_017.41m), (m.RateType!.Value, m.AnnualRate!.Value, m.Margin, m.MonthlyPayment!.Value));
        Assert.Equal(T0.AddMinutes(20), m.UpdatedAt);
        Assert.Empty(m.DequeueNewTransitions());
    }

    [Fact]
    public void Sign_WithoutChosenRate_IsRefused()
    {
        var m = Mortgage.Submit(User, Application(), At(0));
        m.Approve(At(1));

        var ex = Assert.Throws<InvalidMortgageStateException>(() => m.Sign(At(2)));

        Assert.Contains("without choosing a rate", ex.Message);
        Assert.Equal(MortgageState.Approved, m.State);
        Assert.Null(m.SignedAt);
    }

    [Fact]
    public void Sign_RecordsSigningTime()
    {
        var m = In(MortgageState.Approved);

        m.Sign(At(5));

        Assert.Equal(T0.AddMinutes(5), m.SignedAt);
    }

    [Fact]
    public void MarkOverdueThenRegularize_SetsAndClearsDelinquentSince()
    {
        var m = In(MortgageState.Active);

        m.MarkOverdue(new DateOnly(2027, 1, 28), At(5));
        Assert.Equal(new DateOnly(2027, 1, 28), m.DelinquentSince);

        m.Regularize(At(6));
        Assert.Null(m.DelinquentSince);
        Assert.Equal(MortgageState.Active, m.State);
    }

    [Fact]
    public void CloseRepaid_RecordsReasonAndUnsubscribesFromEuribor()
    {
        var m = In(MortgageState.Active);
        m.IsSubscribedToEuribor = true;

        m.CloseRepaid(At(5));

        Assert.Equal((MortgageState.Closed, ClosureReason.Repaid, T0.AddMinutes(5)), (m.State, m.ClosureReason!.Value, m.ClosedAt!.Value));
        Assert.False(m.IsSubscribedToEuribor);
    }

    [Fact]
    public void Terminate_RecordsReasonAndUnsubscribesFromEuribor()
    {
        var m = In(MortgageState.Delinquent);
        m.IsSubscribedToEuribor = true;

        m.Terminate(At(5, StateChange.AdminActor, "90 days delinquent"));

        Assert.Equal((MortgageState.Closed, ClosureReason.Terminated), (m.State, m.ClosureReason!.Value));
        Assert.False(m.IsSubscribedToEuribor);
        Assert.Equal("admin", Assert.Single(m.DequeueNewTransitions()).Actor);
    }

    [Fact]
    public void StartRepayment_OutsideActiveOrWithoutSchedule_IsRefused()
    {
        var approved = In(MortgageState.Approved);
        var active = In(MortgageState.Active);
        var line = new EuroGlobe.Mortgages.Calculation.ScheduleLine(1, new DateOnly(2027, 1, 28), 100m, 10m, 110m, 0m);

        Assert.Throws<InvalidOperationException>(() => approved.StartRepayment([line], T0));
        Assert.Throws<InvalidOperationException>(() => active.StartRepayment([], T0));
    }

    [Fact]
    public void StartRepayment_StoresScheduleWithoutSubscribing()
    {
        var m = In(MortgageState.Active);
        var lines = EuroGlobe.Mortgages.Calculation.AmortizationCalculator.Schedule(200_000m, 0.0415m, 300, new DateOnly(2026, 12, 28));

        m.StartRepayment(lines, T0.AddMinutes(9));

        Assert.Equal((300, 200_000m, 300, new DateOnly(2026, 12, 28)), (m.Installments.Count, m.RemainingPrincipal, m.RemainingTermMonths, m.NextDueDate!.Value));
        Assert.Equal(T0.AddMinutes(9), m.DisbursedAt);
        Assert.False(m.IsSubscribedToEuribor); // the EuriborPublisher subscribes it (ADR-M012)
        Assert.All(m.Installments, i => Assert.Equal(m.Id, i.MortgageId));
    }

    [Fact]
    public void DequeueNewTransitions_ReturnsEachTransitionOnce()
    {
        var m = Mortgage.Submit(User, Application(), At(0));
        m.Approve(At(1));

        Assert.Equal(2, m.DequeueNewTransitions().Count);
        Assert.Empty(m.DequeueNewTransitions());
        Assert.Equal(2, m.StateTransitions.Count);
    }

    [Fact]
    public void StateChange_UserActor_IdentifiesTheUser()
    {
        Assert.Equal("user:11111111-1111-1111-1111-111111111111", StateChange.UserActor(User));
    }

    [Fact]
    public void States_ForEachEnumValue_ReturnsMatchingStateObject()
    {
        foreach (var state in Enum.GetValues<MortgageState>())
        {
            Assert.Equal(state, MortgageStates.For(state).Name);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => MortgageStates.For((MortgageState)42));
    }
}
