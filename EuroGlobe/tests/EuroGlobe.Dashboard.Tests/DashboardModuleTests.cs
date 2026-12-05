using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Dashboard.Tests;

public sealed class DashboardModuleTests
{
    [Fact]
    public void RegisteredOnce_EvenIfAddedTwice()
    {
        var services = new ServiceCollection();

        services.AddDashboardModule().AddDashboardModule();

        var registration = Assert.Single(services, s => s.ServiceType == typeof(IDashboardService));
        Assert.Equal((typeof(DashboardService), ServiceLifetime.Scoped), (registration.ImplementationType, registration.Lifetime));
    }
}
