namespace EuroGlobe.Leasing.Domain.Insurance;

internal interface IInsurancePackage
{
    decimal MonthlyPrice();

    string Describe();
}
