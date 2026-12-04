namespace EuroGlobe.Leasing.Domain;

internal sealed class Vehicle
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Model { get; init; } = "";

    public string Vin { get; init; } = "";

    public decimal Price { get; init; }

    public int Stock { get; init; }

    public string DealerName { get; init; } = "";
}
