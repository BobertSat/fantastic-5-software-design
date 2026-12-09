using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Tests.Fakes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Mortgages.Tests.Api;

/// <summary>
/// The real API (<c>Program</c>) in memory. Settings are explicit so a local appsettings.Development.json
/// can't change the result.
/// </summary>
internal sealed class MortgagesApi(params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
{
    public const string UserHeader = HeaderCurrentUser.Header;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", "");
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddScoped<ICurrentUser, HeaderCurrentUser>();
            services.AddSingleton<IKycStatusService>(new SwitchableKycGate());
        });
    }

    /// <summary>A client that acts as <paramref name="userId"/> (the test-only header, see <see cref="HeaderCurrentUser"/>).</summary>
    public HttpClient ClientFor(Guid userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(UserHeader, userId.ToString());
        return client;
    }

    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
