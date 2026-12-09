namespace EuroGlobe.Mortgages.Domain.States;

/// <summary>
/// State pattern (spec §6.3, Fig. 8; ADR-M006). Each state allows only its own operations; everything else
/// throws <see cref="InvalidMortgageStateException"/> (409). States hold no data, so one instance each is shared.
/// </summary>
internal abstract class MortgageStateBase
{
    public abstract MortgageState Name { get; }

    public virtual void Approve(Mortgage mortgage, StateChange change) => throw Denied("approve");

    public virtual void Reject(Mortgage mortgage, IReadOnlyList<string> reasons, StateChange change) => throw Denied("reject");

    public virtual void SelectRate(Mortgage mortgage, RateSelection selection, DateTimeOffset at) => throw Denied("choose a rate for");

    public virtual void Sign(Mortgage mortgage, StateChange change) => throw Denied("sign");

    public virtual void MarkOverdue(Mortgage mortgage, DateOnly overdueSince, StateChange change) => throw Denied("mark overdue");

    public virtual void Regularize(Mortgage mortgage, StateChange change) => throw Denied("regularize");

    public virtual void EnsureCanRepayEarly(Mortgage mortgage) => throw Denied("repay early");

    public virtual void EnsureCanPayInstallments(Mortgage mortgage) => throw Denied("pay installments of");

    public virtual void CloseRepaid(Mortgage mortgage, StateChange change) => throw Denied("close");

    public virtual void Terminate(Mortgage mortgage, StateChange change) => throw Denied("terminate");

    protected InvalidMortgageStateException Denied(string action) => new(Name, action);
}

/// <summary>Submitted; the automatic scoring decides (ADR-M006).</summary>
internal sealed class UnderReviewState : MortgageStateBase
{
    public override MortgageState Name => MortgageState.UnderReview;

    public override void Approve(Mortgage mortgage, StateChange change) => mortgage.MoveTo(MortgageState.Approved, change);

    public override void Reject(Mortgage mortgage, IReadOnlyList<string> reasons, StateChange change)
    {
        mortgage.SetRejectionReasons(reasons);
        mortgage.MoveTo(MortgageState.Rejected, change);
    }
}

/// <summary>Approved; the customer chooses fixed or variable (SCR-08) and signs (SCR-09).</summary>
internal sealed class ApprovedState : MortgageStateBase
{
    public override MortgageState Name => MortgageState.Approved;

    /// <summary>Choosing again replaces the previous choice; there is no transition.</summary>
    public override void SelectRate(Mortgage mortgage, RateSelection selection, DateTimeOffset at) => mortgage.ApplyRate(selection, at);

    public override void Sign(Mortgage mortgage, StateChange change)
    {
        if (mortgage.RateType is null)
        {
            throw Denied("sign without choosing a rate for");
        }

        mortgage.MarkSigned(change.At);
        mortgage.MoveTo(MortgageState.Active, change);
    }
}

/// <summary>Signed and disbursed; installments are being paid.</summary>
internal sealed class ActiveState : MortgageStateBase
{
    public override MortgageState Name => MortgageState.Active;

    public override void MarkOverdue(Mortgage mortgage, DateOnly overdueSince, StateChange change)
    {
        mortgage.SetDelinquentSince(overdueSince);
        mortgage.MoveTo(MortgageState.Delinquent, change);
    }

    public override void EnsureCanRepayEarly(Mortgage mortgage)
    {
    }

    public override void EnsureCanPayInstallments(Mortgage mortgage)
    {
    }

    public override void CloseRepaid(Mortgage mortgage, StateChange change)
    {
        mortgage.MarkClosed(ClosureReason.Repaid, change.At);
        mortgage.MoveTo(MortgageState.Closed, change);
    }
}

/// <summary>An installment is overdue. Only paying everything or termination leaves this state.</summary>
internal sealed class DelinquentState : MortgageStateBase
{
    public override MortgageState Name => MortgageState.Delinquent;

    public override void EnsureCanPayInstallments(Mortgage mortgage)
    {
    }

    public override void Regularize(Mortgage mortgage, StateChange change)
    {
        mortgage.SetDelinquentSince(null);
        mortgage.MoveTo(MortgageState.Active, change);
    }

    public override void Terminate(Mortgage mortgage, StateChange change)
    {
        mortgage.MarkClosed(ClosureReason.Terminated, change.At);
        mortgage.MoveTo(MortgageState.Closed, change);
    }
}

/// <summary>Final: the application was declined.</summary>
internal sealed class RejectedState : MortgageStateBase
{
    public override MortgageState Name => MortgageState.Rejected;
}

/// <summary>Final: repaid or terminated.</summary>
internal sealed class ClosedState : MortgageStateBase
{
    public override MortgageState Name => MortgageState.Closed;
}

internal static class MortgageStates
{
    private static readonly Dictionary<MortgageState, MortgageStateBase> All = new MortgageStateBase[]
    {
        new UnderReviewState(), new ApprovedState(), new ActiveState(),
        new DelinquentState(), new RejectedState(), new ClosedState(),
    }.ToDictionary(s => s.Name);

    public static MortgageStateBase For(MortgageState state) =>
        All.TryGetValue(state, out var instance)
            ? instance
            : throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown mortgage state.");
}
