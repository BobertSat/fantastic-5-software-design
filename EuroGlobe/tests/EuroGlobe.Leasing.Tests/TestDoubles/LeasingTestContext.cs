using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Leasing.Tests.TestDoubles;

internal static class LeasingTestContext
{
    public const string AnyConnectionString = "Host=localhost;Database=unused;Username=u;Password=p";

    public static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    public static LeasingOptions DefaultOptions() => LeasingOptionsLoader.Load(Configuration());

    // The production registration (AddLeasingModule) with the given settings.
    public static ServiceProvider BuildModule(params (string Key, string? Value)[] settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLeasingModule(Configuration(settings));
        return services.BuildServiceProvider(validateScopes: true);
    }
}
