namespace EuroGlobe.Mortgages.Calculation;

/// <summary>When installments fall due (ADR-M020).</summary>
internal static class RepaymentCalendar
{
    /// <summary>The latest day of the month an installment can fall due, so every month has it.</summary>
    public const int LatestDueDay = 28;

    /// <summary>
    /// One month after signing, on the signing day-of-month clamped to 28: signed on 30 January, the first
    /// installment is due on 28 February and then on the 28th of every month.
    /// </summary>
    public static DateOnly FirstDueDate(DateOnly signedOn)
    {
        var nextMonth = signedOn.AddMonths(1);
        return new DateOnly(nextMonth.Year, nextMonth.Month, Math.Min(signedOn.Day, LatestDueDay));
    }
}
