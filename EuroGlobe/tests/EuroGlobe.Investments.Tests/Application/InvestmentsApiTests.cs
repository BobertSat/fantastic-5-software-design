using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Investments.MarketData;
using EuroGlobe.Investments.Tests.Postgres;
using EuroGlobe.Investments.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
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

    private sealed class Api(string connectionString, FakeKycStatusService kyc) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:EuroGlobe", connectionString);
            builder.UseSetting("Jobs:SchedulerEnabled", "false");
            builder.UseSetting("Identity:Jwt:SigningKey", "");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpContextAccessor();
                services.RemoveAll<ICurrentUser>();
                services.AddScoped<ICurrentUser, HeaderCurrentUser>();
                services.RemoveAll<IKycStatusService>();
                services.AddSingleton<IKycStatusService>(kyc);
                services.RemoveAll<IMarketPriceService>();
                services.AddScoped<IMarketPriceService, FakeMarketPriceService>();
            });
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
        var api = new Api(await postgres.CreateDatabaseAsync(), _kyc);
        _apis.Add(api);
        return api.Client(userId);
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
    [InlineData("GET", "/api/investments/orders")]
    [InlineData("GET", "/api/investments/round-ups")]
    public async Task UserEndpoints_NotSignedIn_401(string method, string url)
    {
        var client = await ClientAsync();
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "PUT")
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

        Assert.Equal(0m, portfolio.GetProperty("investedEur").GetDecimal());
        Assert.True(portfolio.GetProperty("pricesComplete").GetBoolean());
        Assert.Equal(0, orders.GetArrayLength());
        Assert.Equal(0, roundUps.GetArrayLength());
    }

    [Theory]
    [InlineData("/api/investments/orders?take=0")]
    [InlineData("/api/investments/round-ups?take=500")]
    public async Task Lists_TakeOutOfRange_400(string url)
    {
        var client = await ClientAsync(Jonas);

        var problem = await ProblemAsync(await client.GetAsync(url), HttpStatusCode.BadRequest);

        Assert.True(problem.GetProperty("errors").TryGetProperty("take", out _));
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode}: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(body).RootElement;
    }
}
