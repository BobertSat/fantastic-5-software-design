using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Tests.TestDoubles;

namespace EuroGlobe.Leasing.Tests.Domain;

public sealed class PaymentCalculatorTests
{
    private static readonly LeasingOptions Options = LeasingTestContext.DefaultOptions();
    private static readonly PaymentCalculator Calculator = new(Options);
    private static readonly IInsurancePackage FullKasko = new BaseInsurance(BaseInsuranceType.FullKasko, Options.InsurancePrices);

    [Fact]
    public void SpecExample_GivesAbout429()
    {
        var fee = Calculator.MonthlyFee(56_200m, 5_620m, 36, 20_000, FullKasko);

        Assert.Equal(428.42m, fee);
        Assert.InRange(fee, 428.00m, 430.00m);
    }

    [Fact]
    public void SpecExample_ResidualIs70PercentOfPrice()
    {
        Assert.Equal(70m, Calculator.ResidualPercent(36, 20_000));
        Assert.Equal(39_340m, Calculator.ResidualValue(56_200m, 36, 20_000));
    }

    [Theory]
    [InlineData(15_000, 20_000)]
    [InlineData(20_000, 30_000)]
    public void MoreKilometres_GiveAHigherFee(int fewerKm, int moreKm)
    {
        var lower = Calculator.MonthlyFee(56_200m, 5_620m, 36, fewerKm, FullKasko);
        var higher = Calculator.MonthlyFee(56_200m, 5_620m, 36, moreKm, FullKasko);

        Assert.True(higher > lower, $"{moreKm} km: {higher}, {fewerKm} km: {lower}");
    }

    [Theory]
    [InlineData(24, 36)]
    [InlineData(36, 48)]
    public void ShorterTerm_GivesAHigherFee(int shorter, int longer)
    {
        var shortFee = Calculator.MonthlyFee(56_200m, 5_620m, shorter, 20_000, FullKasko);
        var longFee = Calculator.MonthlyFee(56_200m, 5_620m, longer, 20_000, FullKasko);

        Assert.True(shortFee > longFee, $"{shorter} months: {shortFee}, {longer} months: {longFee}");
    }

    [Theory]
    [InlineData(15_000, 72)]
    [InlineData(15_001, 70)]
    [InlineData(20_000, 70)]
    [InlineData(30_000, 66)]
    [InlineData(10_000, 72)]
    public void Residual_DropsPerStartedStepAboveBaseMileage(int annualKm, decimal expectedPercent)
    {
        Assert.Equal(expectedPercent, Calculator.ResidualPercent(36, annualKm));
    }

    [Fact]
    public void HigherDownPayment_GivesALowerFee()
    {
        var none = Calculator.MonthlyFee(56_200m, 0m, 36, 20_000, FullKasko);
        var some = Calculator.MonthlyFee(56_200m, 5_620m, 36, 20_000, FullKasko);

        Assert.True(some < none);
    }

    [Fact]
    public void MaximumDownPayment_LeavesOnlyFinanceAndInsurance()
    {
        // Down payment = price - residual, so nothing is left to depreciate: 78,680 x 0.000625 + 60 = 109.175.
        var fee = Calculator.MonthlyFee(56_200m, 16_860m, 36, 20_000, FullKasko);

        Assert.Equal(109.18m, fee);
    }

    [Fact]
    public void HalfCent_RoundsAwayFromZero()
    {
        var options = LeasingTestContext.DefaultOptions();
        options.MoneyFactor = 0m;
        options.ResidualPercentByTerm[24] = 50m;
        options.InsurancePrices.FullKasko = 10m;
        var calculator = new PaymentCalculator(options);

        // (1000.24 - 500 - 500.12) / 24 = 0.005, plus 10.00 insurance.
        var fee = calculator.MonthlyFee(1_000.24m, 500m, 24, 15_000, new BaseInsurance(BaseInsuranceType.FullKasko, options.InsurancePrices));

        Assert.Equal(10.01m, fee);
    }

    [Fact]
    public void Insurance_IsAddedOnTop()
    {
        var withAddOns = new TravelCoverage(new ExtendedWarranty(FullKasko, Options.InsurancePrices), Options.InsurancePrices);

        var plain = Calculator.MonthlyFee(56_200m, 5_620m, 36, 20_000, FullKasko);
        var decorated = Calculator.MonthlyFee(56_200m, 5_620m, 36, 20_000, withAddOns);

        Assert.Equal(23m, decorated - plain);
    }

    [Fact]
    public void TermWithoutResidual_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Calculator.MonthlyFee(56_200m, 0m, 12, 20_000, FullKasko));
    }

    [Fact]
    public void InvalidInputs_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Calculator.MonthlyFee(0m, 0m, 36, 20_000, FullKasko));
        Assert.Throws<ArgumentOutOfRangeException>(() => Calculator.MonthlyFee(56_200m, -1m, 36, 20_000, FullKasko));
        Assert.Throws<ArgumentNullException>(() => Calculator.MonthlyFee(56_200m, 0m, 36, 20_000, null!));
    }
}
