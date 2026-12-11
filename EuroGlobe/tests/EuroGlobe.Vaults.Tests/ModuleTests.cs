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

        Assert.Equal((10, 2, TimeSpan.FromHours(24)), (options.MaxMembers, options.DefaultThreshold, options.WithdrawalExpiry));
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("7.00:00:01")]
    public void Options_InvalidWithdrawalExpiry_IsRejected(string expiry)
    {
        var result = new VaultsOptionsValidator().Validate(null, new VaultsOptions { WithdrawalExpiry = TimeSpan.Parse(expiry) });

        Assert.True(result.Failed);
        Assert.Contains("Vaults:WithdrawalExpiry", result.FailureMessage);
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

    [Fact]
    public void Module_RegistersNoCurrentUserOfItsOwn()
    {
        var services = new ServiceCollection();

        services.AddVaultsModule(TestSupport.Configuration());

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(EuroGlobe.Contracts.Interfaces.ICurrentUser));
    }

    [Fact]
    public void Module_RegistersTheDashboardSummary()
    {
        var services = new ServiceCollection();

        services.AddVaultsModule(TestSupport.Configuration());

        var registration = Assert.Single(services, d => d.ServiceType == typeof(EuroGlobe.Contracts.Interfaces.IVaultSummaryService));
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
    }

    [Fact]
    public void Module_PaysThroughTheAccountsModule()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TestSupport.Environment("Development"));
        services.AddVaultsModule(TestSupport.Configuration());
        services.AddSingleton<EuroGlobe.Contracts.Interfaces.IAccountService>(new TestDoubles.StubAccountService());
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();

        Assert.IsType<EuroGlobe.Vaults.Application.AccountServiceVaultGateway>(
            scope.ServiceProvider.GetRequiredService<EuroGlobe.Vaults.Application.IVaultAccountGateway>());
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
    [InlineData(EuroGlobe.Vaults.Domain.Withdrawals.WithdrawalStatus.Expired, "\"Expired\"")]
    [InlineData(EuroGlobe.Vaults.Domain.Withdrawals.WithdrawalDecision.Reject, "\"Reject\"")]
    public void Enums_SerializeAsNames(object value, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(value, value.GetType()));
    }
}
