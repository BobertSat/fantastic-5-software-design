using EuroGlobe.Leasing.Persistence;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Leasing.Tests;

public sealed class LeasingModuleTests
{
    [Fact]
    public void AddLeasingModule_RegistersNoCurrentUserOfItsOwn()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();

        services.AddLeasingModule(TestDoubles.LeasingTestContext.Configuration());

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(EuroGlobe.Contracts.Interfaces.ICurrentUser));
    }

    [Fact]
    public void AddLeasingModule_RegistersTheDashboardSummary()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();

        services.AddLeasingModule(TestDoubles.LeasingTestContext.Configuration());

        var registration = Assert.Single(services, d => d.ServiceType == typeof(EuroGlobe.Contracts.Interfaces.ILeasingSummaryService));
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
    }

    [Fact]
    public void AddLeasingModule_RegistersOptionsSingleton()
    {
        using var provider = LeasingTestContext.BuildModule(("Leasing:Unused", "x"));

        Assert.Same(provider.GetRequiredService<LeasingOptions>(), provider.GetRequiredService<LeasingOptions>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void DbContext_WithoutConnectionString_FailsOnlyWhenUsed(string? connectionString)
    {
        using var provider = LeasingTestContext.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        using var scope = provider.CreateScope();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<LeasingDbContext>());

        Assert.Equal(LeasingModule.MissingConnectionStringMessage, ex.Message);
    }

    [Fact]
    public void DbContext_WithConnectionString_UsesLeasingSchemaAndOwnHistoryTable()
    {
        // Building the model doesn't open a connection, so no database is needed here.
        using var provider = LeasingTestContext.BuildModule(("ConnectionStrings:EuroGlobe", LeasingTestContext.AnyConnectionString));
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<LeasingDbContext>();
        var relational = RelationalOptionsExtension.Extract(db.GetService<IDbContextOptions>());

        Assert.Equal("leasing", db.Model.GetDefaultSchema());
        Assert.Equal(("leasing", "__EFMigrationsHistory"), (relational.MigrationsHistoryTableSchema, relational.MigrationsHistoryTableName));
    }
}
