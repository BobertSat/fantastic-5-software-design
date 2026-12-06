using EuroGlobe.Mortgages.Calculation;
using EuroGlobe.Mortgages.Domain.States;

namespace EuroGlobe.Mortgages.Domain;

/// <summary>Who and when, for every lifecycle change (written to <c>mortgage_state_transitions</c> and the audit log).</summary>
internal sealed record StateChange(DateTimeOffset At, string Actor, string? Reason = null)
{
    public const string SystemActor = "system";
    public const string AdminActor = "admin";

    public static string UserActor(Guid userId) => $"user:{userId}";
}

/// <summary>The application facts from SCR-06 (validated by the application service before this is built).</summary>
internal sealed record MortgageApplicationData(
    Guid AccountId,
    decimal PropertyValue,
    decimal DownPayment,
    decimal Amount,
    int TermMonths,
    MortgagePurpose Purpose,
    decimal NetMonthlyIncome,
    decimal ExistingMonthlyDebt,
    string IncomeProofDocumentRef,
    bool CreditCheckConsent);

/// <summary>The terms chosen on SCR-08.</summary>
internal sealed record RateSelection(RateType RateType, decimal AnnualRate, decimal? Margin, decimal MonthlyPayment);

internal sealed partial class Mortgage
{
    // Transitions made since the aggregate was loaded; the application service audits them after saving.
    private readonly List<StateTransition> _newTransitions = [];

    /// <summary>The state object for <see cref="State"/>, which decides what is allowed.</summary>
    internal MortgageStateBase CurrentState => MortgageStates.For(State);

    /// <summary>Spec Story 1: a submitted application starts in UnderReview.</summary>
    public static Mortgage Submit(Guid userId, MortgageApplicationData data, StateChange change)
    {
        var mortgage = new Mortgage
        {
            UserId = userId,
            AccountId = data.AccountId,
            PropertyValue = data.PropertyValue,
            DownPayment = data.DownPayment,
            PrincipalAmount = data.Amount,
            TermMonths = data.TermMonths,
            Purpose = data.Purpose,
            NetMonthlyIncome = data.NetMonthlyIncome,
            ExistingMonthlyDebt = data.ExistingMonthlyDebt,
            IncomeProofDocumentRef = data.IncomeProofDocumentRef,
            CreditCheckConsent = data.CreditCheckConsent,
            RemainingPrincipal = data.Amount,
            RemainingTermMonths = data.TermMonths,
            CreatedAt = change.At,
        };
        mortgage.RecordTransition(from: null, MortgageState.UnderReview, change);
        return mortgage;
    }

    public void Approve(StateChange change) => CurrentState.Approve(this, change);

    public void Reject(IReadOnlyList<string> reasons, StateChange change) => CurrentState.Reject(this, reasons, change);

    public void SelectRate(RateSelection selection, DateTimeOffset at) => CurrentState.SelectRate(this, selection, at);

    public void Sign(StateChange change) => CurrentState.Sign(this, change);

    public void MarkOverdue(DateOnly overdueSince, StateChange change) => CurrentState.MarkOverdue(this, overdueSince, change);

    public void Regularize(StateChange change) => CurrentState.Regularize(this, change);

    /// <summary>Checks that an early repayment is allowed now (the amounts are handled in Phase 10).</summary>
    public void EnsureCanRepayEarly() => CurrentState.EnsureCanRepayEarly(this);

    public void CloseRepaid(StateChange change) => CurrentState.CloseRepaid(this, change);

    public void Terminate(StateChange change) => CurrentState.Terminate(this, change);

    /// <summary>
    /// After signing: stores the repayment schedule, starts tracking the balance and, for a variable rate, subscribes
    /// the mortgage to Euribor changes (Observer, spec §6.2; ADR-M012).
    /// </summary>
    public void StartRepayment(IReadOnlyList<ScheduleLine> schedule, DateTimeOffset disbursedAt)
    {
        if (State != MortgageState.Active || schedule.Count == 0)
        {
            throw new InvalidOperationException("Repayment starts only once, right after signing.");
        }

        Installments.AddRange(schedule.Select(line => new Installment
        {
            MortgageId = Id,
            Seq = line.Seq,
            DueDate = line.DueDate,
            PrincipalPart = line.PrincipalPart,
            InterestPart = line.InterestPart,
            Amount = line.Amount,
        }));
        RemainingPrincipal = PrincipalAmount;
        RemainingTermMonths = schedule.Count;
        NextDueDate = schedule[0].DueDate;
        DisbursedAt = disbursedAt;
        IsSubscribedToEuribor = RateType == Domain.RateType.Variable;
        UpdatedAt = disbursedAt;
    }

    /// <summary>Returns and forgets the transitions recorded since the last call.</summary>
    public IReadOnlyList<StateTransition> DequeueNewTransitions()
    {
        var transitions = _newTransitions.ToList();
        _newTransitions.Clear();
        return transitions;
    }

    // --- Used only by the state classes ---

    internal void MoveTo(MortgageState to, StateChange change)
    {
        var from = State;
        State = to;
        RecordTransition(from, to, change);
    }

    internal void ApplyRate(RateSelection selection, DateTimeOffset at)
    {
        RateType = selection.RateType;
        AnnualRate = selection.AnnualRate;
        Margin = selection.Margin;
        MonthlyPayment = selection.MonthlyPayment;
        UpdatedAt = at;
    }

    internal void SetRejectionReasons(IReadOnlyList<string> reasons) => RejectionReasons = [.. reasons];

    internal void MarkSigned(DateTimeOffset at) => SignedAt = at;

    internal void SetDelinquentSince(DateOnly? since) => DelinquentSince = since;

    internal void MarkClosed(ClosureReason reason, DateTimeOffset at)
    {
        ClosureReason = reason;
        ClosedAt = at;
        IsSubscribedToEuribor = false; // Observer: a finalised mortgage is unsubscribed (spec §6.2)
    }

    private void RecordTransition(MortgageState? from, MortgageState to, StateChange change)
    {
        var transition = new StateTransition
        {
            MortgageId = Id,
            Sequence = ++LastTransitionSequence,
            FromState = from,
            ToState = to,
            Reason = change.Reason,
            At = change.At,
            Actor = change.Actor,
        };
        StateTransitions.Add(transition);
        _newTransitions.Add(transition);
        UpdatedAt = change.At;
    }
}
