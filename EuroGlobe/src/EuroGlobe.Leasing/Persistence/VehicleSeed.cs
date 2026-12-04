using EuroGlobe.Leasing.Domain;

namespace EuroGlobe.Leasing.Persistence;

// The demo catalog. Fixed ids so the migration is stable and the demo can refer to them.
internal static class VehicleSeed
{
    public static readonly Guid AudiQ4Id = new("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1001");
    public static readonly Guid TeslaModel3Id = new("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1002");
    public static readonly Guid PorscheTaycanId = new("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1003");
    public static readonly Guid VolkswagenId4Id = new("3f1c2a90-6b1e-4c2e-9a51-0a7d4e5b1004");

    public static readonly Vehicle[] All =
    [
        new() { Id = AudiQ4Id, Model = "Audi Q4 45 e-tron", Vin = "WAUZZZF40RA000001", Price = 56_200m, Stock = 3, DealerName = "Audi Vilnius" },
        new() { Id = TeslaModel3Id, Model = "Tesla Model 3 Long Range", Vin = "5YJ3E1EB0RF000002", Price = 49_990m, Stock = 5, DealerName = "Tesla Vilnius" },

        // Above the mock insurer's limit, so its approval is always declined.
        new() { Id = PorscheTaycanId, Model = "Porsche Taycan 4S", Vin = "WP0ZZZY1ZRS000003", Price = 120_000m, Stock = 2, DealerName = "Porsche Vilnius" },

        // Out of stock, so the mock dealer always declines it.
        new() { Id = VolkswagenId4Id, Model = "Volkswagen ID.4", Vin = "WVGZZZE2ZRP000004", Price = 45_500m, Stock = 0, DealerName = "VW Vilnius" },
    ];
}
