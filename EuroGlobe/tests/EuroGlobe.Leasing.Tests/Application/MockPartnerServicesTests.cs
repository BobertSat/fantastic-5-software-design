using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Leasing.Tests.Application;

public sealed class MockPartnerServicesTests
{
    private static LeasingContract ContractFor(decimal vehiclePrice) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 36, 20_000, vehiclePrice, 0m, vehiclePrice * 0.7m,
            BaseInsuranceType.FullKasko, false, false, 60m, 500m, TestContracts.CreatedAt);

    [Theory]
    [InlineData(56_200, true)]
    [InlineData(100_000, true)]
    [InlineData(100_000.01, false)]
    [InlineData(120_000, false)]
    public async Task Insurer_RefusesOnlyCarsAboveTheInsurableLimit(decimal price, bool approved)
    {
        var insurer = new MockInsuranceService(LeasingTestContext.DefaultOptions());

        var result = await insurer.ValidateInsuranceAsync(ContractFor(price));

        Assert.Equal(approved, result.Approved);
        Assert.Equal(approved ? null : "Insurer declined: vehicle value above insurable limit", result.Reason);
    }

    [Fact]
    public async Task Insurer_LimitComesFromOptions()
    {
        var options = LeasingTestContext.DefaultOptions();
        options.Mocks.MaxInsurableVehiclePrice = 50_000m;

        var result = await new MockInsuranceService(options).ValidateInsuranceAsync(ContractFor(56_200m));

        Assert.False(result.Approved);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    public async Task Dealer_RefusesOnlyCarsOutOfStock(int stock, bool approved)
    {
        var vehicle = new Vehicle { Model = "VW ID.4", Price = 45_500m, Stock = stock };

        var result = await new MockDealerService().ConfirmVehicleAvailabilityAsync(vehicle);

        Assert.Equal(approved, result.Approved);
        Assert.Equal(approved ? null : "Dealer: vehicle not available", result.Reason);
        Assert.Equal(stock, vehicle.Stock);
    }

    [Fact]
    public void Module_RegistersTheMocksBehindTheInterfaces()
    {
        using var provider = LeasingTestContext.BuildModule();
        using var scope = provider.CreateScope();

        Assert.IsType<MockInsuranceService>(scope.ServiceProvider.GetRequiredService<IInsuranceService>());
        Assert.IsType<MockDealerService>(scope.ServiceProvider.GetRequiredService<IDealerService>());
    }

    [Fact]
    public void Options_InvalidInsurableLimit_FailsAtStartup()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => LeasingTestContext.BuildModule(("Leasing:Mocks:MaxInsurableVehiclePrice", "0")));

        Assert.Contains("Mocks:MaxInsurableVehiclePrice", ex.Message);
    }
}
