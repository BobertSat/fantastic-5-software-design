using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EuroGlobe.Leasing.Tests.Api;

/// <summary>
/// The real API (<c>Program</c>) in memory. Every relevant setting is set explicitly so a developer's
/// local appsettings.Development.json can't change the result.
/// </summary>
internal sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = new()
    {
        ["ConnectionStrings:EuroGlobe"] = "",
        ["Jobs:SchedulerEnabled"] = "false",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }
    }
}
