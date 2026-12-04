using EuroGlobe.Leasing.Tests.TestDoubles;

namespace EuroGlobe.Leasing.Tests;

public sealed class LeasingOptionsTests
{
    private static LeasingOptions Load(params (string Key, string? Value)[] settings) =>
        LeasingOptionsLoader.Load(LeasingTestContext.Configuration(settings));

    [Fact]
    public void EmptySection_GivesTheDocumentedDefaults()
    {
        var options = Load();

        Assert.Equal([24, 36, 48], options.AllowedTermMonths);
        Assert.Equal([15_000, 20_000, 30_000], options.AllowedAnnualKm);
        Assert.Equal(new Dictionary<int, decimal> { [24] = 78m, [36] = 72m, [48] = 66m }, options.ResidualPercentByTerm);
        Assert.Equal((15_000, 5_000, 2m), (options.BaseAnnualKm, options.MileageStepKm, options.ResidualReductionPercentPerStep));
        Assert.Equal(0.000625m, options.MoneyFactor);
        Assert.Equal((60m, 40m, 15m, 8m), (options.InsurancePrices.FullKasko, options.InsurancePrices.Franchise,
            options.InsurancePrices.ExtendedWarranty, options.InsurancePrices.TravelCoverage));
    }

    [Fact]
    public void ConfiguredValues_ReplaceTheDefaults()
    {
        var options = Load(
            ("Leasing:AllowedTermMonths:0", "12"),
            ("Leasing:AllowedTermMonths:1", "24"),
            ("Leasing:ResidualPercentByTerm:12", "85"),
            ("Leasing:ResidualPercentByTerm:24", "80"),
            ("Leasing:MoneyFactor", "0.001"),
            ("Leasing:InsurancePrices:TravelCoverage", "9.5"));

        Assert.Equal([12, 24], options.AllowedTermMonths);
        Assert.Equal(new Dictionary<int, decimal> { [12] = 85m, [24] = 80m }, options.ResidualPercentByTerm);
        Assert.Equal(0.001m, options.MoneyFactor);
        Assert.Equal(9.5m, options.InsurancePrices.TravelCoverage);
        Assert.Equal(60m, options.InsurancePrices.FullKasko);
    }

    [Theory]
    [InlineData("Leasing:AllowedTermMonths:0", "0", "AllowedTermMonths")]
    [InlineData("Leasing:AllowedAnnualKm:0", "-5", "AllowedAnnualKm")]
    [InlineData("Leasing:BaseAnnualKm", "0", "BaseAnnualKm")]
    [InlineData("Leasing:MileageStepKm", "0", "MileageStepKm")]
    [InlineData("Leasing:ResidualReductionPercentPerStep", "-1", "ResidualReductionPercentPerStep")]
    [InlineData("Leasing:ResidualReductionPercentPerStep", "40", "residual for")]
    [InlineData("Leasing:MoneyFactor", "-0.1", "MoneyFactor")]
    [InlineData("Leasing:MoneyFactor", "0.5", "MoneyFactor")]
    [InlineData("Leasing:ResidualPercentByTerm:24", "100", "residual for 24 months")]
    [InlineData("Leasing:InsurancePrices:FullKasko", "0", "InsurancePrices:FullKasko")]
    [InlineData("Leasing:InsurancePrices:Franchise", "-1", "InsurancePrices:Franchise")]
    [InlineData("Leasing:InsurancePrices:ExtendedWarranty", "0", "InsurancePrices:ExtendedWarranty")]
    [InlineData("Leasing:InsurancePrices:TravelCoverage", "0", "InsurancePrices:TravelCoverage")]
    public void InvalidValue_FailsAtStartupWithAClearMessage(string key, string value, string expectedInMessage)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load((key, value)));

        Assert.Contains(expectedInMessage, ex.Message);
    }

    [Fact]
    public void DuplicateTerms_Fail()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load(("Leasing:AllowedTermMonths:0", "24"), ("Leasing:AllowedTermMonths:1", "24")));

        Assert.Contains("AllowedTermMonths", ex.Message);
    }

    [Fact]
    public void AllowedTermWithoutResidual_Fails()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load(("Leasing:AllowedTermMonths:0", "60")));

        Assert.Equal("Leasing:ResidualPercentByTerm has no value for the allowed term of 60 months.", ex.Message);
    }

    [Fact]
    public void AddLeasingModule_WithInvalidOptions_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => LeasingTestContext.BuildModule(("Leasing:MoneyFactor", "1")));
    }
}
