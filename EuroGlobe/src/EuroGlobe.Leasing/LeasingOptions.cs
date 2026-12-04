using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace EuroGlobe.Leasing;

public sealed class LeasingOptions
{
    public const string SectionName = "Leasing";

    // Collections start empty and get their defaults after binding, because the configuration binder
    // appends to a pre-filled list instead of replacing it. A collection set in config replaces the default.
    public List<int> AllowedTermMonths { get; set; } = [];

    public List<int> AllowedAnnualKm { get; set; } = [];

    public Dictionary<int, decimal> ResidualPercentByTerm { get; set; } = [];

    public int BaseAnnualKm { get; set; } = 15_000;

    public int MileageStepKm { get; set; } = 5_000;

    public decimal ResidualReductionPercentPerStep { get; set; } = 2m;

    public decimal MoneyFactor { get; set; } = 0.000625m;

    public InsurancePriceOptions InsurancePrices { get; set; } = new();

    public MockOptions Mocks { get; set; } = new();

    public KycOptions Kyc { get; set; } = new();
}

public sealed class InsurancePriceOptions
{
    public decimal FullKasko { get; set; } = 60m;

    public decimal Franchise { get; set; } = 40m;

    public decimal ExtendedWarranty { get; set; } = 15m;

    public decimal TravelCoverage { get; set; } = 8m;
}

public sealed class MockOptions
{
    public decimal MaxInsurableVehiclePrice { get; set; } = 100_000m;
}

public sealed class KycOptions
{
    public List<Guid> UnverifiedUserIds { get; set; } = [];
}

internal static class LeasingOptionsLoader
{
    internal const decimal MaxMoneyFactor = 0.01m;

    internal static readonly int[] DefaultTermMonths = [24, 36, 48];
    internal static readonly int[] DefaultAnnualKm = [15_000, 20_000, 30_000];
    internal static readonly Dictionary<int, decimal> DefaultResidualPercentByTerm = new() { [24] = 78m, [36] = 72m, [48] = 66m };

    public static LeasingOptions Load(IConfiguration configuration)
    {
        var options = configuration.GetSection(LeasingOptions.SectionName).Get<LeasingOptions>() ?? new LeasingOptions();
        ApplyDefaults(options);
        Validate(options);
        return options;
    }

    private static void ApplyDefaults(LeasingOptions options)
    {
        if (options.AllowedTermMonths.Count == 0)
        {
            options.AllowedTermMonths = [.. DefaultTermMonths];
        }

        if (options.AllowedAnnualKm.Count == 0)
        {
            options.AllowedAnnualKm = [.. DefaultAnnualKm];
        }

        if (options.ResidualPercentByTerm.Count == 0)
        {
            options.ResidualPercentByTerm = new Dictionary<int, decimal>(DefaultResidualPercentByTerm);
        }
    }

    private static void Validate(LeasingOptions options)
    {
        if (options.AllowedTermMonths.Any(t => t <= 0) || options.AllowedTermMonths.Distinct().Count() != options.AllowedTermMonths.Count)
        {
            throw Invalid("Leasing:AllowedTermMonths must hold distinct positive numbers of months.");
        }

        if (options.AllowedAnnualKm.Any(k => k <= 0) || options.AllowedAnnualKm.Distinct().Count() != options.AllowedAnnualKm.Count)
        {
            throw Invalid("Leasing:AllowedAnnualKm must hold distinct positive distances.");
        }

        if (options.BaseAnnualKm <= 0)
        {
            throw Invalid("Leasing:BaseAnnualKm must be greater than 0.");
        }

        if (options.MileageStepKm <= 0)
        {
            throw Invalid("Leasing:MileageStepKm must be greater than 0.");
        }

        if (options.ResidualReductionPercentPerStep < 0)
        {
            throw Invalid("Leasing:ResidualReductionPercentPerStep must not be negative.");
        }

        if (options.MoneyFactor < 0 || options.MoneyFactor > MaxMoneyFactor)
        {
            throw Invalid($"Leasing:MoneyFactor must be between 0 and {Format(MaxMoneyFactor)}.");
        }

        var calculator = new Domain.PaymentCalculator(options);
        foreach (var term in options.AllowedTermMonths)
        {
            if (!options.ResidualPercentByTerm.ContainsKey(term))
            {
                throw Invalid($"Leasing:ResidualPercentByTerm has no value for the allowed term of {term} months.");
            }

            foreach (var km in options.AllowedAnnualKm)
            {
                var percent = calculator.ResidualPercent(term, km);
                if (percent is <= 0 or >= 100)
                {
                    throw Invalid(
                        $"Leasing: the residual for {term} months and {km} km a year must be between 0 and 100 %, but is {Format(percent)} %.");
                }
            }
        }

        RequirePositive(options.InsurancePrices.FullKasko, "FullKasko");
        RequirePositive(options.InsurancePrices.Franchise, "Franchise");
        RequirePositive(options.InsurancePrices.ExtendedWarranty, "ExtendedWarranty");
        RequirePositive(options.InsurancePrices.TravelCoverage, "TravelCoverage");

        if (options.Mocks.MaxInsurableVehiclePrice <= 0)
        {
            throw Invalid("Leasing:Mocks:MaxInsurableVehiclePrice must be greater than 0.");
        }
    }

    private static void RequirePositive(decimal price, string name)
    {
        if (price <= 0)
        {
            throw Invalid($"Leasing:InsurancePrices:{name} must be greater than 0.");
        }
    }

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static InvalidOperationException Invalid(string message) => new(message);
}
