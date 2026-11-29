namespace EuroGlobe.Leasing.Domain;

/// <summary>A car in the leasing catalog, sold through a dealer.</summary>
internal sealed class Vehicle
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Model { get; init; } = "";

    public string Vin { get; init; } = "";

    public decimal Price { get; init; }

    public int Stock { get; init; }

    public string DealerName { get; init; } = "";
}
