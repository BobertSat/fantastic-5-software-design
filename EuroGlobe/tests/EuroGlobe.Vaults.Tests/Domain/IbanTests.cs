using EuroGlobe.Vaults.Domain;

namespace EuroGlobe.Vaults.Tests.Domain;

public sealed class IbanTests
{
    [Fact]
    public void Generate_IsValidLithuanianIban()
    {
        var iban = Iban.Generate();

        Assert.Equal(20, iban.Length);
        Assert.StartsWith("LT", iban);
        Assert.True(Iban.IsValid(iban));
    }

    [Theory]
    [InlineData("LT12 1000 0111 0100 1000")]
    [InlineData("lt121000011101001000")]
    [InlineData("DE89370400440532013000")]
    public void IsValid_RealIbans_InAnySpacingOrCase(string iban)
    {
        Assert.True(Iban.IsValid(iban));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("LT121000011101001001")]
    [InlineData("LT12100001110")]
    [InlineData("LT1210000111010010001234567890123456")]
    [InlineData("LT12-1000-0111-0100-1000")]
    [InlineData("1212100001110100100")]
    public void IsValid_BadChecksumLengthOrCharacters_IsFalse(string? iban)
    {
        Assert.False(Iban.IsValid(iban));
    }

    [Fact]
    public void Normalize_RemovesSpacesAndUppercases()
    {
        Assert.Equal("LT121000011101001000", Iban.Normalize("lt12 1000 0111 0100 1000"));
    }
}
