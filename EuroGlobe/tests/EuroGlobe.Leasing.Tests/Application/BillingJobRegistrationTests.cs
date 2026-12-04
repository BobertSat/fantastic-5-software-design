using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Jobs;
using EuroGlobe.Jobs.Registry;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace EuroGlobe.Leasing.Tests.Application;

public sealed class BillingJobRegistrationTests
{
    private sealed class ProductionEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;

        public string ApplicationName { get; set; } = "EuroGlobe.Leasing.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    // The jobs module and the leasing module registered together, as Program.cs does.
    private static ServiceProvider BuildWithJobs(string? connectionString)
    {
        var configuration = LeasingTestContext.Configuration(
            ("ConnectionStrings:EuroGlobe", connectionString), ("Jobs:SchedulerEnabled", "false"));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEuroGlobeJobs(configuration, new ProductionEnvironment());
        services.AddLeasingModule(configuration);
        services.AddSingleton<IAccountService>(new FakeAccountService());
        services.AddSingleton<IAuditLog>(new FakeAuditLog());
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    public void WithDatabase_TheBillingJobIsRegisteredDailyAtTwo()
    {
        using var provider = BuildWithJobs(LeasingTestContext.AnyConnectionString);

        var job = provider.GetRequiredService<IJobRegistry>().Find("leasing-billing");

        Assert.NotNull(job);
        Assert.Equal("daily at 02:00 UTC", job.Schedule.ToString());
    }

    [Fact]
    public void WithoutDatabase_TheJobIsLeftOut_AndTheRegistryStillWorks()
    {
        using var provider = BuildWithJobs("");

        var registry = provider.GetRequiredService<IJobRegistry>();

        Assert.Null(registry.Find("leasing-billing"));
        Assert.Empty(registry.Jobs);
    }
}
