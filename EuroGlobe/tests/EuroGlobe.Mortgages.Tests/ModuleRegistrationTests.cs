using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Mortgages.Application;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Mortgages.Tests;

public sealed class ModuleRegistrationTests
{
    [Fact]
    public void AddMortgagesModule_LeavesTheCurrentUserAndKycToTheIdentityModule()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMortgagesModule(TestSupport.Configuration());

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ICurrentUser) || d.ServiceType == typeof(IKycStatusService));
    }

    [Fact]
    public void AddMortgagesModule_RegistersTheSummaryContract()
    {
        using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", "Host=localhost;Database=unused;Username=u;Password=p"));
        using var scope = provider.CreateScope();

        Assert.IsType<MortgageSummaryService>(scope.ServiceProvider.GetRequiredService<IMortgageSummaryService>());
    }

    [Fact]
    public void RequireUserId_SignedIn_ReturnsTheId()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id, new StubCurrentUser(id).RequireUserId());
    }

    [Fact]
    public void RequireUserId_NobodySignedIn_Throws401()
    {
        var ex = Assert.Throws<MortgageUnauthenticatedException>(() => new StubCurrentUser(null).RequireUserId());

        Assert.Equal("UNAUTHENTICATED", ex.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void DbContext_WithoutConnectionString_FailsOnlyWhenUsed(string? connectionString)
    {
        using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", connectionString));
        using var scope = provider.CreateScope();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<MortgagesDbContext>());

        Assert.Equal(MortgagesModule.MissingConnectionStringMessage, ex.Message);
    }

    [Fact]
    public void DbContext_WithConnectionString_UsesMortgagesSchema()
    {
        using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", "Host=localhost;Database=unused;Username=u;Password=p"));
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<MortgagesDbContext>();

        Assert.Equal("mortgages", db.Model.GetDefaultSchema());
    }

    [Theory]
    [InlineData(MortgageState.UnderReview, "\"UnderReview\"")]
    [InlineData(MortgagePurpose.BuyToLet, "\"BuyToLet\"")]
    [InlineData(RateType.Variable, "\"Variable\"")]
    [InlineData(ClosureReason.Terminated, "\"Terminated\"")]
    [InlineData(InstallmentStatus.Overdue, "\"Overdue\"")]
    [InlineData(EarlyRepaymentMode.ReducePayment, "\"ReducePayment\"")]
    public void Enums_SerializeAsNames(object value, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(value, value.GetType()));
    }

    private sealed class StubCurrentUser(Guid? userId) : ICurrentUser
    {
        public Guid? UserId { get; } = userId;
    }
}
