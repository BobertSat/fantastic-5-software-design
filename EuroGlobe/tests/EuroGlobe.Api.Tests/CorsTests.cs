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

// Outside Development: no Cors:AllowedOrigins set, so no browser frontend is allowed.
public class ProductionApiFactory : ApiFactory
{
    protected override string Environment => "Production";
}

// Outside Development with the configured frontend.
public sealed class ConfiguredProductionApiFactory : ProductionApiFactory
{
    public const string Frontend = "https://app.euroglobe.example";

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
        var response = await Cors.GetAsync(api.CreateClient(), "http://localhost:5173");

        Assert.Equal(["*"], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task CredentialsAreNeverAllowed()
    {
        var response = await Cors.PreflightAsync(api.CreateClient(), "http://localhost:5173");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }
}

public class ProductionCorsTests(ConfiguredProductionApiFactory api) : IClassFixture<ConfiguredProductionApiFactory>
{
    [Fact]
    public async Task TheConfiguredFrontend_IsAllowed()
    {
        var response = await Cors.PreflightAsync(api.CreateClient(), ConfiguredProductionApiFactory.Frontend);

        Assert.Equal([ConfiguredProductionApiFactory.Frontend], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task ARealRequest_FromTheConfiguredFrontend_GetsTheHeader()
    {
        var response = await Cors.GetAsync(api.CreateClient(), ConfiguredProductionApiFactory.Frontend);

        Assert.Equal([ConfiguredProductionApiFactory.Frontend], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task AnyOtherOrigin_IsNotAllowed()
    {
        var response = await Cors.PreflightAsync(api.CreateClient(), "http://localhost:5173");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}

public class UnconfiguredProductionCorsTests(ProductionApiFactory api) : IClassFixture<ProductionApiFactory>
{
    [Fact]
    public async Task NoOrigin_IsAllowed_UntilOneIsConfigured()
    {
        var preflight = await Cors.PreflightAsync(api.CreateClient(), "http://localhost:5173");
        var request = await Cors.GetAsync(api.CreateClient(), "http://localhost:5173");

        Assert.False(preflight.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(request.Headers.Contains("Access-Control-Allow-Origin"));
    }
}

public class AllowedOriginsSettingTests
{
    [Theory]
    [InlineData("https://a.example/, https://b.example", "https://a.example")]
    [InlineData("https://a.example/, https://b.example", "https://b.example")]
    [InlineData("https://a.example/", "https://a.example")]
    public async Task OneValue_CanListSeveralOrigins_WithOrWithoutATrailingSlash(string setting, string origin)
    {
        using var api = WithOrigins(setting);

        var response = await Cors.PreflightAsync(api.CreateClient(), origin);

        Assert.Equal([origin], response.Headers.GetValues("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void AStar_StopsTheApiFromStarting_OutsideDevelopment()
    {
        using var api = WithOrigins("*");

        var error = Assert.Throws<InvalidOperationException>(() => api.CreateClient());

        Assert.Contains("only in Development", error.Message);
    }

    private static WebApplicationFactory<Program> WithOrigins(string setting) =>
        new ProductionApiFactory().WithWebHostBuilder(builder => builder.UseSetting("Cors:AllowedOrigins", setting));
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

    // "/" needs no login or database (Production has no in-memory fallback); CORS headers are added on any path.
    public static Task<HttpResponseMessage> GetAsync(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Origin", origin);
        return client.SendAsync(request);
    }
}
