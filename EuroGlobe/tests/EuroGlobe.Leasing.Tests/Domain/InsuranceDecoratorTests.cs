using EuroGlobe.Leasing.Domain.Insurance;

namespace EuroGlobe.Leasing.Tests.Domain;

public sealed class InsuranceDecoratorTests
{
    private static readonly InsurancePriceOptions Prices = new();

    [Theory]
    [InlineData(BaseInsuranceType.FullKasko, false, false, 60, "Full Kasko")]
    [InlineData(BaseInsuranceType.FullKasko, true, false, 75, "Full Kasko + Extended warranty")]
    [InlineData(BaseInsuranceType.FullKasko, false, true, 68, "Full Kasko + Travel coverage")]
    [InlineData(BaseInsuranceType.FullKasko, true, true, 83, "Full Kasko + Extended warranty + Travel coverage")]
    [InlineData(BaseInsuranceType.Franchise, false, false, 40, "Franchise")]
    [InlineData(BaseInsuranceType.Franchise, true, false, 55, "Franchise + Extended warranty")]
    [InlineData(BaseInsuranceType.Franchise, false, true, 48, "Franchise + Travel coverage")]
    [InlineData(BaseInsuranceType.Franchise, true, true, 63, "Franchise + Extended warranty + Travel coverage")]
    public void EveryCombination_AddsEachAddOnPriceToTheBase(BaseInsuranceType type, bool warranty, bool travel, decimal expectedPrice, string expectedDescription)
    {
        IInsurancePackage package = new BaseInsurance(type, Prices);
        if (warranty)
        {
            package = new ExtendedWarranty(package, Prices);
        }

        if (travel)
        {
            package = new TravelCoverage(package, Prices);
        }

        Assert.Equal(expectedPrice, package.MonthlyPrice());
        Assert.Equal(expectedDescription, package.Describe());
    }

    [Fact]
    public void Decorators_WrapInAnyOrder_SamePrice()
    {
        var warrantyFirst = new TravelCoverage(new ExtendedWarranty(new BaseInsurance(BaseInsuranceType.FullKasko, Prices), Prices), Prices);
        var travelFirst = new ExtendedWarranty(new TravelCoverage(new BaseInsurance(BaseInsuranceType.FullKasko, Prices), Prices), Prices);

        Assert.Equal(warrantyFirst.MonthlyPrice(), travelFirst.MonthlyPrice());
    }

    [Fact]
    public void Prices_ComeFromOptions()
    {
        var prices = new InsurancePriceOptions { FullKasko = 70.50m, ExtendedWarranty = 9.25m };

        var package = new ExtendedWarranty(new BaseInsurance(BaseInsuranceType.FullKasko, prices), prices);

        Assert.Equal(79.75m, package.MonthlyPrice());
    }

    [Fact]
    public void BaseInsurance_UnknownType_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BaseInsurance((BaseInsuranceType)99, Prices));
    }

    [Fact]
    public void Decorator_WithoutInnerPackage_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new TravelCoverage(null!, Prices));
    }
}
