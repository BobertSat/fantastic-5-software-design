using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Tests.Domain;

public sealed class LithuanianPersonalCodeTests
{
    [Theory]
    [InlineData("39405120001")] // man, 1994-05-12
    [InlineData("38801020007")] // man, 1988-01-02
    [InlineData("60001010007")] // woman, 2000-01-01
    [InlineData("10001010002")] // man, 1800-01-01
    [InlineData("49602290004")] // woman, 1996-02-29 (leap year)
    [InlineData("39405120107")] // checksum comes from the second weight set
    [InlineData("39405120090")] // both weight sets give 10, so the checksum is 0
    public void IsValid_RealCode_ReturnsTrue(string code)
    {
        Assert.True(LithuanianPersonalCode.IsValid(code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3940512000")] // 10 digits
    [InlineData("394051200011")] // 12 digits
    [InlineData("3940512000A")]
    [InlineData("39405120000")] // the spec's SCR-01A example: wrong checksum
    [InlineData("79405120001")] // first digit must be 1-6
    [InlineData("09405120001")]
    [InlineData("39413120001")] // month 13
    [InlineData("39902290001")] // 1999-02-29 doesn't exist
    public void IsValid_BadCode_ReturnsFalse(string? code)
    {
        Assert.False(LithuanianPersonalCode.IsValid(code));
    }
}
