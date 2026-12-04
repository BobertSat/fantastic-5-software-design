using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Leasing.Tests.Api;

// The real API (Program) in memory. Every relevant setting is set explicitly so a developer's
// local appsettings.Development.json can't change the result.
internal sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["ConnectionStrings:EuroGlobe"] = "",
        ["Jobs:SchedulerEnabled"] = "false",
    };

    private readonly Action<IServiceCollection>? _testServices;

    public ApiFactory(string connectionString = "", Action<IServiceCollection>? testServices = null, params (string Key, string Value)[] overrides)
    {
        _settings["ConnectionStrings:EuroGlobe"] = connectionString;
        foreach (var (key, value) in overrides)
        {
            _settings[key] = value;
        }

        _testServices = testServices;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        if (_testServices is not null)
        {
            builder.ConfigureTestServices(_testServices);
        }
    }

    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
