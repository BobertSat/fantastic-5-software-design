using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace EuroGlobe.Vaults.Tests;

internal static class TestSupport
{
    public static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    public static IHostEnvironment Environment(string name) => new HostingEnvironment { EnvironmentName = name };

    // The production registration (AddVaultsModule) with the given settings.
    public static ServiceProvider BuildModule(params (string Key, string? Value)[] settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Environment(Environments.Development));
        services.AddVaultsModule(Configuration(settings));
        return services.BuildServiceProvider(validateScopes: true);
    }
}
