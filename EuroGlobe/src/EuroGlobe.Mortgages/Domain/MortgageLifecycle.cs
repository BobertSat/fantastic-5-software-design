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

    /// <summary>Checks that an early repayment is allowed now (Active only; ADR-M021).</summary>
    public void EnsureCanRepayEarly() => CurrentState.EnsureCanRepayEarly(this);

    /// <summary>
    /// The installments an early repayment of <paramref name="amount"/> would rebuild (ADR-M021). Active only (409);
    /// nothing may be due (422 <c>INSTALLMENTS_DUE</c>, so arrears are never skipped); at most the remaining
    /// principal (422 <c>AMOUNT_EXCEEDS_REMAINING</c>).
    /// </summary>
    public FutureSchedule FutureForEarlyRepayment(decimal amount, DateOnly today)
    {
        EnsureCanRepayEarly();
        if (UnpaidDueOn(today).Count > 0)
        {
            throw new MortgageRuleViolationException("INSTALLMENTS_DUE", "An installment is due. Pay it before repaying early.");
        }

        if (amount > RemainingPrincipal)
        {
            throw new MortgageRuleViolationException("AMOUNT_EXCEEDS_REMAINING",
                FormattableString.Invariant($"At most the remaining principal, {RemainingPrincipal:0.00} EUR, can be repaid."));
        }

        var future = ScheduledInstallments();
        return new FutureSchedule(future.Sum(i => i.PrincipalPart), future.Sum(i => i.InterestPart), future.Count,
            MonthlyPayment!.Value, AnnualRate!.Value, future[0].DueDate);
    }

    /// <summary>
    /// Applies an early repayment: the future installments are rewritten in place from <paramref name="plan"/> (the ones
    /// no longer needed are removed), the balance goes down, and a full repayment closes the mortgage (Closed, Repaid).
    /// A variable mortgage that stays open keeps its Euribor subscription.
    /// </summary>
    public EarlyRepayment ApplyEarlyRepayment(decimal amount, EarlyRepaymentPlan plan, StateChange change)
    {
        EnsureCanRepayEarly();
        var future = ScheduledInstallments();
        if (plan.Lines.Count > future.Count)
        {
            throw new InvalidOperationException("An early repayment can't add installments.");
        }

        for (var k = 0; k < future.Count; k++)
        {
            if (k < plan.Lines.Count)
            {
                var line = plan.Lines[k];
                future[k].DueDate = line.DueDate;
                future[k].PrincipalPart = line.PrincipalPart;
                future[k].InterestPart = line.InterestPart;
                future[k].Amount = line.Amount;
            }
            else
            {
                Installments.Remove(future[k]);
            }
        }

        var record = new EarlyRepayment
        {
            MortgageId = Id,
            Amount = amount,
            Mode = plan.Mode,
            OldPayment = MonthlyPayment ?? 0m,
            NewPayment = plan.NewPayment,
            OldTermMonths = future.Count,
            NewTermMonths = plan.NewTermMonths,
            InterestSaved = plan.InterestSaved,
            At = change.At,
        };
        EarlyRepayments.Add(record);

        RemainingPrincipal -= amount;
        if (plan.NewTermMonths > 0)
        {
            MonthlyPayment = plan.NewPayment;
        }

        RefreshProgress(change.At);
        if (RemainingPrincipal == 0)
        {
            CloseRepaid(change);
        }

        return record;
    }

    private List<Installment> ScheduledInstallments() =>
        Installments.Where(i => i.Status == InstallmentStatus.Scheduled).OrderBy(i => i.Seq).ToList();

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
        UpdatedAt = disbursedAt;
    }

    /// <summary>
    /// Observer update (spec §6.2, ADR-M011): a new Euribor gives a new installment on the principal still to be repaid
    /// through the scheduled installments, over the same number of months. Paid and overdue installments keep their
    /// amounts. Returns the recorded change, or null when the mortgage isn't affected or the rate is unchanged.
    /// </summary>
    public RateChange? ApplyNewEuribor(decimal euribor, DateTimeOffset at)
    {
        if (!IsSubscribedToEuribor || RateType != Domain.RateType.Variable || Margin is not { } margin || AnnualRate is not { } oldRate
            || State is not (MortgageState.Active or MortgageState.Delinquent))
        {
            return null;
        }

        var newRate = euribor + margin;
        if (newRate == oldRate)
        {
            return null;
        }

        var oldPayment = MonthlyPayment ?? 0m;
        var newPayment = oldPayment;
        var future = Installments.Where(i => i.Status == InstallmentStatus.Scheduled).OrderBy(i => i.Seq).ToList();
        if (future.Count > 0)
        {
            var lines = AmortizationCalculator.Schedule(future.Sum(i => i.PrincipalPart), newRate, future.Count, future[0].DueDate);
            for (var k = 0; k < future.Count; k++)
            {
                future[k].PrincipalPart = lines[k].PrincipalPart;
                future[k].InterestPart = lines[k].InterestPart;
                future[k].Amount = lines[k].Amount;
            }

            newPayment = AmortizationCalculator.MonthlyPayment(lines.Sum(l => l.PrincipalPart), newRate, future.Count);
        }

        AnnualRate = newRate;
        MonthlyPayment = newPayment;
        UpdatedAt = at;
        var change = new RateChange
        {
            MortgageId = Id,
            OldEuribor = oldRate - margin,
            NewEuribor = euribor,
            OldRate = oldRate,
            NewRate = newRate,
            OldPayment = oldPayment,
            NewPayment = newPayment,
            At = at,
        };
        RateChanges.Add(change);
        return change;
    }

    /// <summary>Unpaid installments due on or before <paramref name="today"/>, oldest first.</summary>
    public IReadOnlyList<Installment> UnpaidDueOn(DateOnly today) =>
        Installments.Where(i => i.Status != InstallmentStatus.Paid && i.DueDate <= today).OrderBy(i => i.Seq).ToList();

    public bool HasOverdueInstallments => Installments.Any(i => i.Status == InstallmentStatus.Overdue);

    /// <summary>Checks that overdue installments can be paid now (Active or Delinquent).</summary>
    public void EnsureCanPayInstallments() => CurrentState.EnsureCanPayInstallments(this);

    /// <summary>Marks installments paid and moves the balance, the remaining term and the next due date on.</summary>
    public void RecordPaid(IReadOnlyList<Installment> paid, DateTimeOffset at)
    {
        EnsureCanPayInstallments();
        foreach (var installment in paid)
        {
            if (installment.Status == InstallmentStatus.Paid)
            {
                throw new InvalidOperationException($"Installment {installment.Seq} is already paid.");
            }

            installment.Status = InstallmentStatus.Paid;
            installment.PaidAt = at;
            installment.PaidAmount = installment.Amount;
            RemainingPrincipal -= installment.PrincipalPart;
        }

        RefreshProgress(at);
    }

    /// <summary>Due installments that couldn't be collected become Overdue.</summary>
    public void RecordMissed(IReadOnlyList<Installment> missed, DateTimeOffset at)
    {
        foreach (var installment in missed)
        {
            installment.Status = InstallmentStatus.Overdue;
        }

        RefreshProgress(at);
    }

    private void RefreshProgress(DateTimeOffset at)
    {
        var unpaid = Installments.Where(i => i.Status != InstallmentStatus.Paid).ToList();
        RemainingTermMonths = unpaid.Count;
        NextDueDate = unpaid.Count == 0 ? null : unpaid.Min(i => i.DueDate);
        UpdatedAt = at;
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
