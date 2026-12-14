using System.Net;
using System.Net.Http.Headers;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Identity.Application;
using EuroGlobe.Identity.Persistence;
using EuroGlobe.Identity.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EuroGlobe.Identity.Tests;

public sealed class ModuleRegistrationTests
{
    /// <summary>The real API without a database or signing key, as in teammates' tests.</summary>
    private sealed class Api(string environment) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:EuroGlobe", "");
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.UseSetting("Identity:Jwt:SigningKey", "");
        }
    }

    [Fact]
    public async Task AddIdentityModule_RegistersTheSharedContractsAndServices()
    {
        await using var provider = TestSupport.BuildModule(("ConnectionStrings:EuroGlobe", "Host=localhost;Database=unused"));
        await using var scope = provider.CreateAsyncScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IKycStatusService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IUserDirectory>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IRegistrationService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAuthService>());
        Assert.Equal(60, provider.GetRequiredService<IOptions<IdentityModuleOptions>>().Value.Jwt.LifetimeMinutes);
    }

    [Theory]
    [InlineData("Host=localhost;Database=unused", "TotpScaService")]
    [InlineData("", "AlwaysTrueSca")] // no database: the mock stays, so in-memory API tests keep working
    public async Task AddIdentityModule_ReplacesAMockScaServiceOnlyWhenADatabaseIsConfigured(string connectionString, string expected)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TestSupport.Environment("Development"));
        services.AddScoped<IScaService, AlwaysTrueSca>(); // what AddAccountsModule does today
        services.AddIdentityModule(TestSupport.Configuration(("ConnectionStrings:EuroGlobe", connectionString)));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        Assert.Single(services, d => d.ServiceType == typeof(IScaService));
        Assert.Equal(expected, scope.ServiceProvider.GetRequiredService<IScaService>().GetType().Name);
    }

    [Fact]
    public async Task AddIdentityModule_UsesTheDatabaseAuditLogOnlyWhenADatabaseIsConfigured()
    {
        static async Task<string> AuditLogTypeAsync(params (string Key, string? Value)[] settings)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(TestSupport.Environment("Development"));
            services.AddSingleton<EuroGlobe.Contracts.Time.IClock>(new Fakes.FakeClock(DateTimeOffset.UtcNow));
            services.AddScoped<IAuditLog, Fakes.RecordingAuditLog>(); // what AddAccountsModule does today (console log)
            services.AddIdentityModule(TestSupport.Configuration(settings));
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            return scope.ServiceProvider.GetRequiredService<IAuditLog>().GetType().Name;
        }

        Assert.Equal("PostgresAuditLog", await AuditLogTypeAsync(("ConnectionStrings:EuroGlobe", "Host=localhost;Database=unused")));
        Assert.Equal("RecordingAuditLog", await AuditLogTypeAsync(("ConnectionStrings:EuroGlobe", "")));
    }

    private sealed class AlwaysTrueSca : IScaService
    {
        public Task<bool> VerifyTotpAsync(Guid userId, string totpCode, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task AddIdentityModule_WithoutConnectionString_ExplainsWhatIsMissingOnUse()
    {
        await using var provider = TestSupport.BuildModule();
        await using var scope = provider.CreateAsyncScope();

        var error = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IdentityDbContext>());

        Assert.Equal(IdentityModule.MissingConnectionStringMessage, error.Message);
    }

    [Fact]
    public void AddIdentityModule_InvalidSettings_FailValidation()
    {
        using var provider = TestSupport.BuildModule(("Identity:Jwt:SigningKey", "too-short"));

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<IdentityModuleOptions>>().Value);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Api_WithoutDatabaseOrSigningKey_StillStartsAndIgnoresTokensItCannotCheck(string environment)
    {
        await using var api = new Api(environment);
        var client = api.CreateClient();
        // A well-formed token signed with some other key: checking it needs the (missing) signing key.
        var options = Options.Create(new IdentityModuleOptions());
        var otherKey = new JwtSigningKey(options, TestSupport.Environment("Development"), NullLogger<JwtSigningKey>.Instance);
        var (token, _) = new JwtTokenService(otherKey, options, TimeProvider.System).Issue(Guid.CreateVersion7());

        var anonymous = await client.GetAsync("/api/health");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var withToken = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, withToken.StatusCode);
    }
}
