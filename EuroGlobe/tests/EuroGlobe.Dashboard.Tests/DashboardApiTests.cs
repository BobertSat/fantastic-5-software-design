using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Dashboard.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EuroGlobe.Dashboard.Tests;

public sealed class DashboardApiTests
{
    private const string UserHeader = "X-Test-User";
    private static readonly Guid Jonas = Guid.NewGuid();

    private sealed class HeaderCurrentUser(IHttpContextAccessor http) : ICurrentUser
    {
        public Guid? UserId => Guid.TryParse(http.HttpContext?.Request.Headers[UserHeader], out var id) ? id : null;
    }

    // The real app without a database; fakes is false to see what the real modules do then.
    private sealed class Api(FakeAccountService? accounts = null, FakeInvestmentSummaryService? investments = null)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", "");
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.UseSetting("Identity:Jwt:SigningKey", "");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpContextAccessor();
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser, HeaderCurrentUser>();
                // Never the real ECB API in a test.
                services.RemoveAll<IExchangeRateService>();
                services.AddSingleton<IExchangeRateService>(new FakeExchangeRateService());
                if (accounts is not null)
                {
                    services.RemoveAll<IAccountService>();
                    services.AddSingleton<IAccountService>(accounts);
                    // With fake accounts, the other modules are faked too, so every section loads.
                    services.RemoveAll<ILeasingSummaryService>();
                    services.AddSingleton<ILeasingSummaryService>(new FakeLeasingSummaryService());
                    services.RemoveAll<IVaultSummaryService>();
                    services.AddSingleton<IVaultSummaryService>(new FakeVaultSummaryService());
                }

                if (investments is not null)
                {
                    services.RemoveAll<IInvestmentSummaryService>();
                    services.AddSingleton<IInvestmentSummaryService>(investments);
                }
            });
        }

        public HttpClient Client(Guid? userId)
        {
            var client = CreateClient();
            if (userId is { } id)
            {
                client.DefaultRequestHeaders.Add(UserHeader, id.ToString());
            }

            return client;
        }
    }

    [Fact]
    public async Task NotSignedIn_401()
    {
        await using var api = new Api(new FakeAccountService(), new FakeInvestmentSummaryService());

        var response = await api.Client(null).GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SignedIn_200WithBothSections()
    {
        var accounts = new FakeAccountService();
        accounts.Accounts.Add(TestData.Account(Jonas, balance: 250m, available: 200m));
        await using var api = new Api(accounts, new FakeInvestmentSummaryService());

        var dashboard = await api.Client(Jonas).GetFromJsonAsync<JsonElement>("/api/dashboard");

        var eur = Assert.Single(dashboard.GetProperty("accounts").GetProperty("totals").EnumerateArray());
        Assert.Equal(("EUR", 250m), (eur.GetProperty("currency").GetString(), eur.GetProperty("balance").GetDecimal()));
        Assert.Equal(125m, dashboard.GetProperty("investments").GetProperty("valueEur").GetDecimal());
        Assert.Equal(80m, dashboard.GetProperty("investments").GetProperty("roundUpsInvestedEur").GetDecimal());
        Assert.Equal(1.08m, dashboard.GetProperty("eurUsd").GetProperty("rate").GetDecimal());
        Assert.Equal((0, 0, 0), (dashboard.GetProperty("leasing").GetArrayLength(), dashboard.GetProperty("vaults").GetArrayLength(),
            dashboard.GetProperty("notifications").GetInt32()));
        Assert.Equal(0, dashboard.GetProperty("unavailable").GetArrayLength());
    }

    // The real modules, no database: Investments can't load, the dashboard still answers.
    [Fact]
    public async Task RealModulesWithoutDatabase_InvestmentsUnavailableButStill200()
    {
        await using var api = new Api();

        var response = await api.Client(Jonas).GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dashboard = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("investments", dashboard.GetProperty("unavailable").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("investments").ValueKind);
    }
}
