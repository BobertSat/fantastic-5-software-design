using System.Net;
using System.Text.Json;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Vaults.Tests;

public sealed class ModuleTests
{
    private sealed class Api(params (string Key, string Value)[] settings) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", "");
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        }
    }

    [Fact]
    public void Options_Defaults()
    {
        using var provider = TestSupport.BuildModule();

        var options = provider.GetRequiredService<IOptions<VaultsOptions>>().Value;

        Assert.Equal((10, 2), (options.MaxMembers, options.DefaultThreshold));
    }

    [Theory]
    [InlineData("2", "2", "MaxMembers")]
    [InlineData("51", "2", "MaxMembers")]
    [InlineData("10", "1", "DefaultThreshold")]
    [InlineData("5", "6", "DefaultThreshold")]
    public void Options_Invalid_AreRejected(string maxMembers, string threshold, string field)
    {
        var result = new VaultsOptionsValidator().Validate(null, new VaultsOptions
        {
            MaxMembers = int.Parse(maxMembers),
            DefaultThreshold = int.Parse(threshold),
        });

        Assert.True(result.Failed);
        Assert.Contains($"Vaults:{field}", result.FailureMessage);
    }

    [Fact]
    public async Task Api_WithVaultsModule_StartsWithAppsettingsValues()
    {
        await using var api = new Api();

        var response = await api.CreateClient().GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(10, api.Services.GetRequiredService<IOptions<VaultsOptions>>().Value.MaxMembers);
    }

    [Fact]
    public async Task Api_InvalidVaultsConfiguration_FailsToStart()
    {
        await using var api = new Api(("Vaults:MaxMembers", "1"));

        var ex = Assert.ThrowsAny<Exception>(() => api.CreateClient());

        Assert.Contains("MaxMembers", ex.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void DbContext_WithoutConnectionString_FailsOnlyWhenUsed(string? connectionString)
    {
        using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        using var scope = provider.CreateScope();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<VaultsDbContext>());

        Assert.Equal(VaultsModule.MissingConnectionStringMessage, ex.Message);
    }

    [Fact]
    public void DbContext_WithConnectionString_UsesVaultsSchema()
    {
        using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", "Host=localhost;Database=unused;Username=u;Password=p"));
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<VaultsDbContext>();

        Assert.Equal("vaults", db.Model.GetDefaultSchema());
    }

    [Theory]
    [InlineData(VaultStatus.Forming, "\"Forming\"")]
    [InlineData(VaultRole.Admin, "\"Admin\"")]
    [InlineData(MemberStatus.Declined, "\"Declined\"")]
    public void Enums_SerializeAsNames(object value, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(value, value.GetType()));
    }
}
