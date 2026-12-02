using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal static class TestContracts
{
    public static readonly DateTimeOffset CreatedAt = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    // The spec example: EUR 56,200 car, EUR 5,620 down, 36 months, 20,000 km, Full Kasko.
    public static LeasingContract New(
        int termMonths = 36,
        Guid? userId = null,
        Guid? accountId = null,
        Guid? vehicleId = null,
        decimal monthlyFee = 428.42m,
        decimal downPayment = 5_620m) =>
        new(
            userId ?? Guid.NewGuid(),
            accountId ?? Guid.NewGuid(),
            vehicleId ?? Guid.NewGuid(),
            termMonths,
            20_000,
            56_200m,
            downPayment,
            39_340m,
            BaseInsuranceType.FullKasko,
            false,
            false,
            60m,
            monthlyFee,
            CreatedAt);
}
