using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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

    // On by default: the test names the user in TestHeaderCurrentUser's header instead of logging in.
    public bool UseTestUser { get; init; } = true;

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

        builder.ConfigureTestServices(services =>
        {
            if (UseTestUser)
            {
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser, TestHeaderCurrentUser>();
            }

            _testServices?.Invoke(services);
        });
    }

    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
