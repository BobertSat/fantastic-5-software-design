namespace EuroGlobe.Leasing.Domain.Insurance;

/// <summary>Decorator: adds the extended warranty to the wrapped package.</summary>
internal sealed class ExtendedWarranty(IInsurancePackage inner, InsurancePriceOptions prices) : InsuranceDecorator(inner)
{
    public override decimal MonthlyPrice() => base.MonthlyPrice() + prices.ExtendedWarranty;

    public override string Describe() => base.Describe() + " + Extended warranty";
}
