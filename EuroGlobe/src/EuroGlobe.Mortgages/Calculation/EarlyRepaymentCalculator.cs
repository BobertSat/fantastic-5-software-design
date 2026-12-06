using EuroGlobe.Mortgages.Domain;

namespace EuroGlobe.Mortgages.Calculation;

/// <summary>The future schedule after an early repayment in one SCR-10 mode (ADR-M021).</summary>
/// <param name="Lines">The new future installments; empty when everything is repaid.</param>
/// <param name="NewPayment">The new monthly installment; 0 when everything is repaid.</param>
/// <param name="InterestSaved">Interest of the old future schedule minus interest of the new one.</param>
internal sealed record EarlyRepaymentPlan(EarlyRepaymentMode Mode, IReadOnlyList<ScheduleLine> Lines, decimal NewPayment, decimal InterestSaved)
{
    public int NewTermMonths => Lines.Count;

    public DateOnly? LastDueDate => Lines.Count == 0 ? null : Lines[^1].DueDate;
}

/// <summary>The future installments that an early repayment rebuilds (the scheduled ones, none of them due yet).</summary>
internal sealed record FutureSchedule(decimal Principal, decimal Interest, int Count, decimal Payment, decimal AnnualRate, DateOnly FirstDueDate);

/// <summary>
/// SCR-10's two options (ADR-M021), in <see cref="decimal"/> like the rest of the schedule math (ADR-M004):
/// <list type="bullet">
/// <item><b>ReduceTerm:</b> the shortest whole term whose annuity installment doesn't exceed the current one
/// (<see cref="AmortizationCalculator.TermForPayment"/>). The installment is recomputed for that term, so it can drop
/// by a few euros; the term is what really shrinks.</item>
/// <item><b>ReducePayment:</b> the same number of installments, a lower one.</item>
/// </list>
/// The new installments keep the old due dates, starting at the first future one.
/// </summary>
internal static class EarlyRepaymentCalculator
{
    /// <returns>The plan, or null when <paramref name="mode"/> is ReducePayment and the installment would round to 0.00.</returns>
    public static EarlyRepaymentPlan? Plan(FutureSchedule future, decimal amount, EarlyRepaymentMode mode)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(amount, future.Principal);

        var left = future.Principal - amount;
        if (left == 0)
        {
            return new EarlyRepaymentPlan(mode, [], 0m, future.Interest);
        }

        var term = mode == EarlyRepaymentMode.ReduceTerm
            ? AmortizationCalculator.TermForPayment(left, future.AnnualRate, future.Payment)
            : future.Count;
        var payment = AmortizationCalculator.MonthlyPayment(left, future.AnnualRate, term);
        if (payment == 0)
        {
            return null;
        }

        var lines = AmortizationCalculator.Schedule(left, future.AnnualRate, term, future.FirstDueDate);
        return new EarlyRepaymentPlan(mode, lines, payment, future.Interest - lines.Sum(l => l.InterestPart));
    }
}
