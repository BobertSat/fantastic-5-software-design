namespace EuroGlobe.Mortgages.Calculation;

/// <summary>One month of an amortization schedule.</summary>
internal sealed record ScheduleLine(int Seq, DateOnly DueDate, decimal PrincipalPart, decimal InterestPart, decimal Amount, decimal RemainingPrincipal);

/// <summary>
/// Annuity math (ADR-M004), all in <see cref="decimal"/>: M = P·r / (1 − (1+r)^−n) with r = annual / 12.
/// Amounts are rounded to cents with <see cref="MidpointRounding.AwayFromZero"/>.
/// </summary>
internal static class AmortizationCalculator
{
    public static decimal RoundMoney(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>The fixed monthly installment that repays <paramref name="principal"/> in <paramref name="termMonths"/>.</summary>
    public static decimal MonthlyPayment(decimal principal, decimal annualRate, int termMonths)
    {
        Validate(principal, annualRate, termMonths);

        var r = annualRate / 12;
        if (r == 0)
        {
            return RoundMoney(principal / termMonths);
        }

        // (1+r)^n by repeated multiplication: Math.Pow would go through double and lose cents.
        var growth = 1m;
        for (var i = 0; i < termMonths; i++)
        {
            growth *= 1 + r;
        }

        return RoundMoney(principal * r * growth / (growth - 1));
    }

    /// <summary>
    /// The full schedule. Each month's interest is the rounded remaining principal × r and the rest of the
    /// installment repays principal; the last installment repays whatever is left, so the principal ends at
    /// exactly zero.
    /// </summary>
    public static IReadOnlyList<ScheduleLine> Schedule(decimal principal, decimal annualRate, int termMonths, DateOnly firstDueDate)
    {
        var payment = MonthlyPayment(principal, annualRate, termMonths);
        var r = annualRate / 12;
        var remaining = principal;
        var lines = new List<ScheduleLine>(termMonths);

        for (var seq = 1; seq <= termMonths; seq++)
        {
            var interest = RoundMoney(remaining * r);
            var principalPart = seq < termMonths ? payment - interest : remaining;
            remaining -= principalPart;
            lines.Add(new ScheduleLine(seq, firstDueDate.AddMonths(seq - 1), principalPart, interest, principalPart + interest, remaining));
        }

        return lines;
    }

    /// <summary>
    /// Early repayment "reduce term" (SCR-10 option 1): the shortest term whose installment does not exceed
    /// <paramref name="maxPayment"/>. The closed form n = −ln(1 − rP/M) / ln(1+r) gives the estimate (double is
    /// fine for a month count); the result is then checked against the exact decimal installment.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The payment doesn't even cover the first month's interest.</exception>
    public static int TermForPayment(decimal principal, decimal annualRate, decimal maxPayment)
    {
        Validate(principal, annualRate, termMonths: 1);
        var r = annualRate / 12;
        if (maxPayment <= RoundMoney(principal * r))
        {
            throw new ArgumentOutOfRangeException(nameof(maxPayment), "The payment must exceed the monthly interest, or the loan is never repaid.");
        }

        var estimate = r == 0
            ? (double)(principal / maxPayment)
            : -Math.Log(1 - (double)(r * principal / maxPayment)) / Math.Log(1 + (double)r);
        var term = Math.Max(1, (int)Math.Ceiling(estimate));

        while (term > 1 && MonthlyPayment(principal, annualRate, term - 1) <= maxPayment)
        {
            term--;
        }

        while (MonthlyPayment(principal, annualRate, term) > maxPayment)
        {
            term++;
        }

        return term;
    }

    private static void Validate(decimal principal, decimal annualRate, int termMonths)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(principal);
        ArgumentOutOfRangeException.ThrowIfNegative(annualRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(termMonths);
    }
}
