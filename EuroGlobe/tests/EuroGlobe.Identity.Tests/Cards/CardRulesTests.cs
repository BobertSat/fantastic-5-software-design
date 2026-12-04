using EuroGlobe.Identity.Cards;

namespace EuroGlobe.Identity.Tests.Cards;

public sealed class CardRulesTests
{
    [Theory]
    [InlineData("4111111111111111")]
    [InlineData("5500005555555559")]
    [InlineData("4012888888881881")]
    public void IsValid_KnownLuhnNumbers_AreValid(string number)
    {
        Assert.True(CardNumber.IsValid(number));
    }

    [Theory]
    [InlineData("4111111111111112")] // wrong check digit
    [InlineData("411111111111111")] // 15 digits
    [InlineData("41111111111111A1")]
    public void IsValid_BadNumbers_AreInvalid(string number)
    {
        Assert.False(CardNumber.IsValid(number));
    }

    [Fact]
    public void Generate_Gives16DigitLuhnNumbersOnOurBin_AndTheyDiffer()
    {
        var numbers = Enumerable.Range(0, 50).Select(_ => CardNumber.Generate()).ToList();

        Assert.All(numbers, n =>
        {
            Assert.True(CardNumber.IsValid(n));
            Assert.StartsWith(CardNumber.Bin, n);
        });
        Assert.True(numbers.Distinct().Count() > 45);
    }

    [Fact]
    public void Mask_KeepsOnlyTheLastFourDigits()
    {
        Assert.Equal("****1111", CardNumber.Mask("4111111111111111"));
    }

    [Theory]
    [InlineData("2841", true)]
    [InlineData("0090", true)]
    [InlineData("1357", true)] // a run, but not by 1
    [InlineData("1111", false)]
    [InlineData("1234", false)]
    [InlineData("9876", false)]
    [InlineData("0123", false)]
    [InlineData("123", false)]
    [InlineData("12345", false)]
    [InlineData("12a4", false)]
    [InlineData(null, false)]
    public void IsAcceptablePin_RejectsShortWrongAndObviousPins(string? pin, bool expected)
    {
        Assert.Equal(expected, CardRules.IsAcceptablePin(pin));
    }

    [Theory]
    [InlineData(0.01, true)]
    [InlineData(10000, true)]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    [InlineData(10000.01, false)]
    [InlineData(10.001, false)]
    public void IsValidLimit_IsAboveZeroUpTo10000WithTwoDecimals(decimal limit, bool expected)
    {
        Assert.Equal(expected, CardRules.IsValidLimit(limit));
    }

    [Theory]
    [InlineData("2026-12-03", "2029-12-31")]
    [InlineData("2028-02-29", "2031-02-28")]
    public void ExpiryFor_IsTheEndOfTheMonthThreeYearsLater(string issued, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), CardRules.ExpiryFor(DateOnly.Parse(issued)));
    }

    [Theory]
    [InlineData("2026-12-03T21:59:59Z", "2026-12-03")] // 23:59:59 in Vilnius (UTC+2, winter)
    [InlineData("2026-12-03T22:00:00Z", "2026-12-04")]
    [InlineData("2026-07-01T20:59:59Z", "2026-07-01")] // 23:59:59 in Vilnius (UTC+3, summer)
    [InlineData("2026-07-01T21:00:00Z", "2026-07-02")]
    public void LimitDay_IsTheCalendarDayInVilnius(string utc, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), CardRules.LimitDay(DateTimeOffset.Parse(utc)));
    }
}
