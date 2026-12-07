using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Jobs;
using EuroGlobe.Jobs.Registry;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EuroGlobe.Vaults.Tests.Application;

public sealed class ExpiryJobRegistrationTests
{
    // The jobs module and the vaults module registered together, as Program.cs does.
    private static ServiceProvider BuildWithJobs(string? connectionString)
    {
        var configuration = TestSupport.Configuration(("ConnectionStrings:EuroGlobe", connectionString), ("Jobs:SchedulerEnabled", "false"));
        var environment = TestSupport.Environment(Environments.Production);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(environment);
        services.AddEuroGlobeJobs(configuration, environment);
        services.AddVaultsModule(configuration);
        services.AddSingleton<IAuditLog>(new FakeAuditLog());
        services.AddSingleton<IAccountService>(new StubAccountService());
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    public void WithDatabase_TheExpiryJobIsRegistered_EveryFiveMinutes()
    {
        using var provider = BuildWithJobs("Host=localhost;Database=unused;Username=u;Password=p");

        var job = provider.GetRequiredService<IJobRegistry>().Find("vault-withdrawal-expiry");

        Assert.NotNull(job);
        Assert.Equal("every 00:05:00", job.Schedule.ToString());
    }

    [Fact]
    public void WithoutDatabase_TheJobIsLeftOut_AndTheRegistryStillWorks()
    {
        using var provider = BuildWithJobs("");

        var registry = provider.GetRequiredService<IJobRegistry>();

        Assert.Null(registry.Find("vault-withdrawal-expiry"));
        Assert.Empty(registry.Jobs);
    }
}
