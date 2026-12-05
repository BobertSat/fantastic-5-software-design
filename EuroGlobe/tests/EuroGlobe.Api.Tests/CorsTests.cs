using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EuroGlobe.Api.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", "");
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
    }
}

public class CorsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("https://frontend.example")]
    public async Task AnyFrontend_PassesThePreflight(string origin)
    {
        var response = await PreflightAsync(origin);

        Assert.Equal(["*"], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    private Task<HttpResponseMessage> PreflightAsync(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/accounts");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");
        return api.CreateClient().SendAsync(request);
    }
}
