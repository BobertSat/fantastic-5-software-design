using EuroGlobe.Mortgages.Calculation;

namespace EuroGlobe.Mortgages.Tests.Calculation;

/// <summary>ADR-M020: first installment one month after signing, on the signing day clamped to 28.</summary>
public sealed class RepaymentCalendarTests
{
    [Theory]
    [InlineData("2026-11-15", "2026-12-15")]
    [InlineData("2026-11-28", "2026-12-28")]
    [InlineData("2026-11-30", "2026-12-28")]
    [InlineData("2026-01-31", "2026-02-28")]
    [InlineData("2028-01-29", "2028-02-28")] // leap year: still the 28th, the same day every month
    [InlineData("2026-12-31", "2027-01-28")] // year rollover
    [InlineData("2026-03-01", "2026-04-01")]
    public void FirstDueDate_IsNextMonthOnSigningDayClampedTo28(string signedOn, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), RepaymentCalendar.FirstDueDate(DateOnly.Parse(signedOn)));
    }
}
