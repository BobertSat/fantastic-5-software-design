using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.Application;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EuroGlobe.Investments.Tests.Application;

// The HTTP side of ADR-I007: routes, 401 without a user, and problem+json with a code for errors.
[Collection(PostgresCollection.Name)]
public sealed class InvestmentsApiTests(PostgresFixture postgres) : IDisposable
{
    private const string UserHeader = "X-Test-User";
    private static readonly Guid Jonas = Guid.NewGuid();

    // The signed-in user comes from a test header instead of a login token.
    private sealed class HeaderCurrentUser(IHttpContextAccessor http) : ICurrentUser
    {
        public Guid? UserId => Guid.TryParse(http.HttpContext?.Request.Headers[UserHeader], out var id) ? id : null;
    }

    private sealed class Api(string connectionString, FakeKycStatusService kyc, FakeAccountService accounts, FakeScaService sca, FakeMarketPriceService prices) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.UseSetting("Identity:Jwt:SigningKey", "");
            builder.UseSetting("Demo:EnableAdminEndpoints", "true");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpContextAccessor();
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser, HeaderCurrentUser>();
                services.RemoveAll<IKycStatusService>();
                services.AddSingleton<IKycStatusService>(kyc);
                services.RemoveAll<IMarketPriceService>();
                services.AddSingleton<IMarketPriceService>(prices);
                services.RemoveAll<IAccountService>();
                services.AddSingleton<IAccountService>(accounts);
                services.RemoveAll<IScaService>();
                services.AddSingleton<IScaService>(sca);
            });
        }

        // The jobs tables, for running a job through the admin endpoint.
        public async Task MigrateJobsAsync()
        {
            await using var scope = Services.CreateAsyncScope();
            var jobs = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "EuroGlobe.Jobs")
                .GetTypes().Single(t => t.IsSubclassOf(typeof(DbContext)));
            await ((DbContext)scope.ServiceProvider.GetRequiredService(jobs)).Database.MigrateAsync();
        }

        // The fixture has already applied the investments migrations.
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

    private readonly FakeKycStatusService _kyc = new();
    private readonly FakeAccountService _accounts = new();
    private readonly FakeScaService _sca = new();
    private readonly FakeMarketPriceService _prices = new();
    private readonly List<Api> _apis = [];

    public void Dispose()
    {
        foreach (var api in _apis)
        {
            api.Dispose();
        }
    }

    private async Task<HttpClient> ClientAsync(Guid? userId = null)
    {
        var api = new Api(await postgres.CreateDatabaseAsync(), _kyc, _accounts, _sca, _prices);
        _apis.Add(api);
        return api.Client(userId);
    }

    [Fact]
    public async Task SnapshotJob_RunFromTheAdminEndpoint_ShowsUpInPerformance()
    {
        _kyc.Verified[Jonas] = true;
        _accounts.AddAccount(Jonas);
        var api = new Api(await postgres.CreateDatabaseAsync(), _kyc, _accounts, _sca, _prices);
        _apis.Add(api);
        await api.MigrateJobsAsync();
        var client = api.Client(Jonas);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/investments/orders", new { asset = "BTC", amountEur = 100m, totpCode = "123456" })).StatusCode);

        var run = await client.PostAsync("/api/admin/jobs/investment-snapshots/run", null);
        var performance = await client.GetFromJsonAsync<JsonElement>("/api/investments/performance?days=1");

        Assert.True(run.IsSuccessStatusCode, await run.Content.ReadAsStringAsync());
        var point = Assert.Single(performance.GetProperty("points").EnumerateArray());
        Assert.Equal((100m, 100m), (point.GetProperty("valueEur").GetDecimal(), point.GetProperty("investedEur").GetDecimal()));
    }

    [Fact]
    public async Task Assets_NoSignInNeeded()
    {
        var client = await ClientAsync();

        var assets = await client.GetFromJsonAsync<JsonElement>("/api/investments/assets");

        var btc = assets.EnumerateArray().Single(a => a.GetProperty("symbol").GetString() == "BTC");
        Assert.Equal(40000m, btc.GetProperty("price").GetProperty("priceEur").GetDecimal());
    }

    [Theory]
    [InlineData("GET", "/api/investments/round-up-settings")]
    [InlineData("PUT", "/api/investments/round-up-settings")]
    [InlineData("GET", "/api/investments/portfolio")]
    [InlineData("GET", "/api/investments/performance")]
    [InlineData("GET", "/api/investments/orders")]
    [InlineData("POST", "/api/investments/orders")]
    [InlineData("POST", "/api/investments/sales")]
    [InlineData("GET", "/api/investments/round-ups")]
    [InlineData("GET", "/api/investments/statement")]
    public async Task UserEndpoints_NotSignedIn_401(string method, string url)
    {
        var client = await ClientAsync();
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method is "PUT" or "POST")
        {
            request.Content = JsonContent.Create(new { enabled = false, multiplier = 1, allocations = new[] { new { asset = "BTC", percent = 100 } } });
        }

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Settings_PutThenGet_RoundTrips()
    {
        _kyc.Verified[Jonas] = true;
        var client = await ClientAsync(Jonas);

        var put = await client.PutAsJsonAsync("/api/investments/round-up-settings", new
        {
            enabled = true,
            multiplier = 3,
            allocations = new[] { new { asset = "BTC", percent = 70m }, new { asset = "SPY", percent = 30m } },
        });
        var settings = await client.GetFromJsonAsync<JsonElement>("/api/investments/round-up-settings");

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.True(settings.GetProperty("enabled").GetBoolean());
        Assert.Equal(3, settings.GetProperty("multiplier").GetInt32());
        Assert.Equal(["BTC", "SPY"], settings.GetProperty("allocations").EnumerateArray().Select(a => a.GetProperty("asset").GetString()));
    }

    [Fact]
    public async Task Settings_Invalid_400WithCodeAndField()
    {
        var client = await ClientAsync(Jonas);

        var response = await client.PutAsJsonAsync("/api/investments/round-up-settings",
            new { enabled = false, multiplier = 11, allocations = new[] { new { asset = "BTC", percent = 100 } } });

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("multiplier", out _));
    }

    [Fact]
    public async Task Settings_MalformedBody_400WithCode()
    {
        var client = await ClientAsync(Jonas);

        var response = await client.PutAsync("/api/investments/round-up-settings",
            new StringContent("""{"enabled":true,"multiplier":"lots"}""", Encoding.UTF8, "application/json"));

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Settings_MissingAllocations_400()
    {
        var client = await ClientAsync(Jonas);

        var response = await client.PutAsJsonAsync("/api/investments/round-up-settings", new { enabled = false, multiplier = 1 });

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").TryGetProperty("allocations", out _));
    }

    [Fact]
    public async Task Settings_TurnOnWithoutKyc_422()
    {
        var client = await ClientAsync(Jonas);

        var response = await client.PutAsJsonAsync("/api/investments/round-up-settings",
            new { enabled = true, multiplier = 1, allocations = new[] { new { asset = "BTC", percent = 100 } } });

        var problem = await ProblemAsync(response, (HttpStatusCode)422);
        Assert.Equal("KYC_NOT_VERIFIED", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task PortfolioOrdersRoundUps_NewUser_EmptyResults()
    {
        var client = await ClientAsync(Jonas);

        var portfolio = await client.GetFromJsonAsync<JsonElement>("/api/investments/portfolio");
        var orders = await client.GetFromJsonAsync<JsonElement>("/api/investments/orders?take=10");
        var roundUps = await client.GetFromJsonAsync<JsonElement>("/api/investments/round-ups");
        var performance = await client.GetFromJsonAsync<JsonElement>("/api/investments/performance");

        Assert.Equal(0m, portfolio.GetProperty("investedEur").GetDecimal());
        Assert.Equal(0m, portfolio.GetProperty("roundUpsInvestedEur").GetDecimal());
        Assert.True(portfolio.GetProperty("pricesComplete").GetBoolean());
        Assert.Equal(0, orders.GetArrayLength());
        Assert.Equal(0, roundUps.GetArrayLength());
        Assert.Equal(0, performance.GetProperty("points").GetArrayLength());
    }

    [Theory]
    [InlineData("/api/investments/orders?take=0", "take")]
    [InlineData("/api/investments/round-ups?take=500", "take")]
    [InlineData("/api/investments/performance?days=0", "days")]
    [InlineData("/api/investments/statement?year=1999", "year")]
    public async Task Lists_OutOfRange_400(string url, string field)
    {
        var client = await ClientAsync(Jonas);

        var problem = await ProblemAsync(await client.GetAsync(url), HttpStatusCode.BadRequest);

        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Statement_IsACsvDownloadWithTheYearsOrders()
    {
        _kyc.Verified[Jonas] = true;
        _accounts.AddAccount(Jonas);
        var client = await ClientAsync(Jonas);
        await client.PostAsJsonAsync("/api/investments/orders", new { asset = "BTC", amountEur = 100m, totpCode = "123456" });

        // Without ?year: all of the user's orders. The API runs on the real clock, so the date isn't checked here.
        var response = await client.GetAsync("/api/investments/statement");
        var bytes = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("euroglobe-investments.csv", response.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]); // so Excel reads it as UTF-8
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(InvestmentStatement.Header, lines[0]);
        Assert.EndsWith("Z,Buy,Manual,BTC,0.0025,40000,100.00,", Assert.Single(lines[1..]));
    }

    [Fact]
    public async Task Buy_ValidCode_201WithTheOrder()
    {
        _kyc.Verified[Jonas] = true;
        _accounts.AddAccount(Jonas);
        var client = await ClientAsync(Jonas);

        var response = await client.PostAsJsonAsync("/api/investments/orders", new { asset = "BTC", amountEur = 100m, totpCode = "123456" });
        var orders = await client.GetFromJsonAsync<JsonElement>("/api/investments/orders");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("BTC", 0.0025m, "Manual"), (order.GetProperty("asset").GetString(), order.GetProperty("units").GetDecimal(), order.GetProperty("source").ToString()));
        Assert.Equal(1, orders.GetArrayLength());
    }

    [Theory]
    [InlineData(FakeScaService.WrongCode, HttpStatusCode.Forbidden, "INVALID_TOTP")]
    [InlineData(null, HttpStatusCode.BadRequest, "VALIDATION_FAILED")]
    public async Task Buy_BadCode_ProblemWithCode(string? code, HttpStatusCode status, string expected)
    {
        _kyc.Verified[Jonas] = true;
        _accounts.AddAccount(Jonas);
        var client = await ClientAsync(Jonas);

        var response = await client.PostAsJsonAsync("/api/investments/orders", new { asset = "BTC", amountEur = 100m, totpCode = code });

        Assert.Equal(expected, (await ProblemAsync(response, status)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Buy_OnlyAStalePrice_503()
    {
        _kyc.Verified[Jonas] = true;
        _accounts.AddAccount(Jonas);
        _prices.Stale["BTC"] = true;
        var client = await ClientAsync(Jonas);

        var response = await client.PostAsJsonAsync("/api/investments/orders", new { asset = "BTC", amountEur = 100m, totpCode = "123456" });

        Assert.Equal("PRICE_UNAVAILABLE", (await ProblemAsync(response, HttpStatusCode.ServiceUnavailable)).GetProperty("code").GetString());
        Assert.Empty(_accounts.Debits);
    }

    [Fact]
    public async Task Buy_SomeoneElsesAccount_404()
    {
        _kyc.Verified[Jonas] = true;
        var client = await ClientAsync(Jonas);

        var response = await client.PostAsJsonAsync("/api/investments/orders", new { asset = "BTC", amountEur = 100m, totpCode = "123456", accountId = Guid.NewGuid() });

        Assert.Equal("ACCOUNT_NOT_FOUND", (await ProblemAsync(response, HttpStatusCode.NotFound)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task BuyThenSellAll_201AndBothOrdersListed()
    {
        _kyc.Verified[Jonas] = true;
        _accounts.AddAccount(Jonas);
        var client = await ClientAsync(Jonas);
        await client.PostAsJsonAsync("/api/investments/orders", new { asset = "BTC", amountEur = 100m, totpCode = "123456" });

        var response = await client.PostAsJsonAsync("/api/investments/sales", new { asset = "BTC", all = true, totpCode = "654321" });
        var orders = await client.GetFromJsonAsync<JsonElement>("/api/investments/orders");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var sale = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Sell", 0.0025m, 100m), (sale.GetProperty("side").GetString(), sale.GetProperty("units").GetDecimal(), sale.GetProperty("amountEur").GetDecimal()));
        Assert.Equal(["Buy", "Sell"], orders.EnumerateArray().Select(o => o.GetProperty("side").GetString()).Order());
        Assert.Equal(100m, Assert.Single(_accounts.Credits).Amount);
    }

    [Fact]
    public async Task Sell_NothingOwned_422WithCode()
    {
        _kyc.Verified[Jonas] = true;
        _accounts.AddAccount(Jonas);
        var client = await ClientAsync(Jonas);

        var response = await client.PostAsJsonAsync("/api/investments/sales", new { asset = "BTC", units = 0.001m, totpCode = "123456" });

        Assert.Equal("NOTHING_TO_SELL", (await ProblemAsync(response, HttpStatusCode.UnprocessableEntity)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Sell_NoUnits_400NamesTheField()
    {
        var client = await ClientAsync(Jonas);

        var response = await client.PostAsJsonAsync("/api/investments/sales", new { asset = "BTC", totpCode = "123456" });

        Assert.True((await ProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors").TryGetProperty("units", out _));
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode}: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(body).RootElement;
    }
}
