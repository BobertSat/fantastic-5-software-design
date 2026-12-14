using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EuroGlobe.Vaults.Tests.Api;

// The real API (Program) in memory against a test database; other modules' services are fakes.
// With realAccounts the vault pays through the real accounts module on the same test database.
internal sealed class ApiFactory(string connectionString, bool realAccounts = false, params (string Key, string Value)[] overrides)
    : WebApplicationFactory<Program>
{
    public static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    public FailingVaultAccountGateway Gateway { get; } = new(new InMemoryVaultAccountGateway());

    public FakeAuditLog Audit { get; } = new();

    public FakeClock Clock { get; } = new(Now);

    public FakeVaultNotifier Notifier { get; } = new();

    // Identity's directory, faked: the test database has no identity tables.
    public FakeUserDirectory Directory { get; } = new();

    // On by default: the test names the user in TestHeaderCurrentUser's header instead of logging in.
    public bool UseTestUser { get; init; } = true;

    public HttpClient ClientFor(Guid userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestHeaderCurrentUser.HeaderName, userId.ToString());
        return client;
    }

    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        builder.UseSetting("Demo:EnableAdminEndpoints", "false");
        foreach (var (key, value) in overrides)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            if (UseTestUser)
            {
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser, TestHeaderCurrentUser>();
            }

            if (!realAccounts)
            {
                services.AddSingleton<IVaultAccountGateway>(Gateway);
            }

            services.AddSingleton<IAuditLog>(Audit);
            services.AddSingleton<IClock>(Clock);
            services.AddSingleton<IScaService>(new FakeScaService());
            services.AddSingleton<IVaultNotifier>(Notifier);
            services.RemoveAll<IUserDirectory>();
            services.AddSingleton<IUserDirectory>(Directory);
        });
    }
}
