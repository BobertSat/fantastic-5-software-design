namespace EuroGlobe.Leasing.Domain.Insurance;

/// <summary>Decorator: adds travel coverage to the wrapped package.</summary>
internal sealed class TravelCoverage(IInsurancePackage inner, InsurancePriceOptions prices) : InsuranceDecorator(inner)
{
    public override decimal MonthlyPrice() => base.MonthlyPrice() + prices.TravelCoverage;

    public override string Describe() => base.Describe() + " + Travel coverage";
}
