namespace EuroGlobe.Leasing.Domain.Insurance;

/// <summary>The mandatory insurance (spec 11.1) at the core of every package; add-ons decorate it.</summary>
internal sealed class BaseInsurance : IInsurancePackage
{
    private readonly decimal _monthlyPrice;

    public BaseInsurance(BaseInsuranceType type, InsurancePriceOptions prices)
    {
        ArgumentNullException.ThrowIfNull(prices);
        _monthlyPrice = type switch
        {
            BaseInsuranceType.FullKasko => prices.FullKasko,
            BaseInsuranceType.Franchise => prices.Franchise,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown base insurance."),
        };
        Type = type;
    }

    public BaseInsuranceType Type { get; }

    public decimal MonthlyPrice() => _monthlyPrice;

    public string Describe() => Type == BaseInsuranceType.FullKasko ? "Full Kasko" : "Franchise";
}
