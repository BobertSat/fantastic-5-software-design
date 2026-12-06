using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EuroGlobe.Api.Tests;

public class ApiFactory : WebApplicationFactory<Program>
{
    protected virtual string Environment => "Development";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environment);
        builder.UseSetting("ConnectionStrings:EuroGlobe", "");
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
    }
}

// Outside Development only the configured frontend is allowed.
public sealed class ProductionApiFactory : ApiFactory
{
    public const string Frontend = "https://app.euroglobe.example";

    protected override string Environment => "Production";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Cors:AllowedOrigins:0", Frontend);
    }
}

public class CorsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("https://frontend.example")]
    public async Task InDevelopment_AnyFrontend_PassesThePreflight(string origin)
    {
        var response = await Cors.PreflightAsync(api.CreateClient(), origin);

        Assert.Equal(["*"], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task ARealRequest_AlsoGetsTheHeader()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/accounts");
        request.Headers.Add("Origin", "http://localhost:5173");

        var response = await api.CreateClient().SendAsync(request);

        Assert.Equal(["*"], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task CredentialsAreNeverAllowed()
    {
        var response = await Cors.PreflightAsync(api.CreateClient(), "http://localhost:5173");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }
}

public class ProductionCorsTests(ProductionApiFactory api) : IClassFixture<ProductionApiFactory>
{
    [Fact]
    public async Task TheConfiguredFrontend_IsAllowed()
    {
        var response = await Cors.PreflightAsync(api.CreateClient(), ProductionApiFactory.Frontend);

        Assert.Equal([ProductionApiFactory.Frontend], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task AnyOtherOrigin_IsNotAllowed()
    {
        var response = await Cors.PreflightAsync(api.CreateClient(), "http://localhost:5173");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}

internal static class Cors
{
    public static Task<HttpResponseMessage> PreflightAsync(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/accounts");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");
        return client.SendAsync(request);
    }
}
