using EuroGlobe.Contracts.Time;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Investments.Tests;

internal static class TestSupport
{
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    public static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    // The production registration (AddInvestmentsModule) with the given settings and a fixed clock.
    public static ServiceProvider BuildModule(params (string Key, string? Value)[] settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IClock>(new FakeClock(Now));
        services.AddInvestmentsModule(Configuration(settings));
        return services.BuildServiceProvider(validateScopes: true);
    }

    public static ServiceProvider BuildModule(string connectionString) =>
        BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
}
