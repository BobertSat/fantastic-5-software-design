using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Accounts.Domain;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Accounts.Tests.Api;

// Test-only stand-in for the login token: the caller is whoever the X-User-Id header names.
internal sealed class HeaderCurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    public Guid? UserId => Guid.TryParse(http.HttpContext?.Request.Headers["X-User-Id"].ToString(), out var id) ? id : null;
}

// Everyone is KYC-verified unless listed.
public sealed class FakeKycStatus : IKycStatusService
{
    public HashSet<Guid> Unverified { get; } = [];

    public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancellationToken = default)
        => Task.FromResult(!Unverified.Contains(userId));
}

public sealed class AccountsApi : WebApplicationFactory<Program>
{
    public FakeKycStatus Kyc { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", "");
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        builder.UseSetting("Demo:EnableAdminEndpoints", "true");
        builder.ConfigureTestServices(services =>
        {
            services.AddScoped<ICurrentUser, HeaderCurrentUser>();
            services.AddSingleton<IKycStatusService>(Kyc);
        });
    }

    public HttpClient ClientFor(Guid userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", userId.ToString());
        return client;
    }
}

public class AccountsEndpointTests(AccountsApi api) : IClassFixture<AccountsApi>
{
    [Fact]
    public async Task Open_CreatesAnEmptyActiveAccountForTheCaller()
    {
        var userId = Guid.NewGuid();

        var response = await api.ClientFor(userId).PostAsJsonAsync("/api/accounts", new { currency = "eur" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var account = await response.Content.ReadFromJsonAsync<AccountSummary>();
        Assert.NotNull(account);
        Assert.Equal(userId, account.OwnerId);
        Assert.Equal("EUR", account.Currency);
        Assert.Equal(0m, account.Balance);
        Assert.Equal("Active", account.Status);
        Assert.True(IbanGenerator.IsValid(account.Iban));
    }

    [Fact]
    public async Task List_ReturnsOnlyTheCallersAccounts()
    {
        var userId = Guid.NewGuid();
        var client = api.ClientFor(userId);
        await client.PostAsJsonAsync("/api/accounts", new { currency = "EUR" });
        await client.PostAsJsonAsync("/api/accounts", new { currency = "USD" });
        await api.ClientFor(Guid.NewGuid()).PostAsJsonAsync("/api/accounts", new { currency = "EUR" });

        var accounts = await client.GetFromJsonAsync<List<AccountSummary>>("/api/accounts");

        Assert.NotNull(accounts);
        Assert.Equal(["EUR", "USD"], accounts.Select(a => a.Currency).Order());
        Assert.All(accounts, a => Assert.Equal(userId, a.OwnerId));
    }

    private static async Task<AccountSummary> OpenAsync(HttpClient client, string currency = "EUR")
    {
        var response = await client.PostAsJsonAsync("/api/accounts", new { currency });
        return (await response.Content.ReadFromJsonAsync<AccountSummary>())!;
    }

    [Fact]
    public async Task Get_OwnAccount_ReturnsIt()
    {
        var client = api.ClientFor(Guid.NewGuid());
        var account = await OpenAsync(client);

        var found = await client.GetFromJsonAsync<AccountSummary>($"/api/accounts/{account.Id}");

        Assert.Equal(account, found);
    }

    [Fact]
    public async Task Get_SomeoneElsesAccount_Is403()
    {
        var account = await OpenAsync(api.ClientFor(Guid.NewGuid()));

        var response = await api.ClientFor(Guid.NewGuid()).GetAsync($"/api/accounts/{account.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Get_UnknownAccount_Is404()
    {
        var response = await api.ClientFor(Guid.NewGuid()).GetAsync($"/api/accounts/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DemoDeposit_AddsMoney_AndShowsInTheTransactions()
    {
        var client = api.ClientFor(Guid.NewGuid());
        var account = await OpenAsync(client);

        var deposit = await client.PostAsJsonAsync($"/api/admin/accounts/{account.Id}/deposit", new { amount = 250.50m });

        Assert.Equal(HttpStatusCode.OK, deposit.StatusCode);
        Assert.Equal(250.50m, (await deposit.Content.ReadFromJsonAsync<AccountSummary>())!.Balance);

        var entry = Assert.Single(await client.GetFromJsonAsync<List<JsonElement>>($"/api/accounts/{account.Id}/transactions") ?? []);
        Assert.Equal("Deposit", entry.GetProperty("type").GetString());
        Assert.Equal(250.50m, entry.GetProperty("amount").GetDecimal());
        Assert.Equal("Demo deposit", entry.GetProperty("description").GetString());
    }

    [Fact]
    public async Task DemoDeposit_ToUnknownAccount_Is404()
    {
        var response = await api.ClientFor(Guid.NewGuid()).PostAsJsonAsync($"/api/admin/accounts/{Guid.NewGuid()}/deposit", new { amount = 10m });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Open_WithoutKyc_Is422Problem()
    {
        var userId = Guid.NewGuid();
        api.Kyc.Unverified.Add(userId);

        var response = await api.ClientFor(userId).PostAsJsonAsync("/api/accounts", new { currency = "EUR" });

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "KYC_NOT_VERIFIED");
    }

    [Theory]
    [InlineData("EU")]
    [InlineData("EURO")]
    [InlineData("XYZ")]
    public async Task Open_WithInvalidCurrency_Is400Problem(string currency)
    {
        var response = await api.ClientFor(Guid.NewGuid()).PostAsJsonAsync("/api/accounts", new { currency });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.234)]
    public async Task DemoDeposit_WithInvalidAmount_Is400Problem(decimal amount)
    {
        var client = api.ClientFor(Guid.NewGuid());
        var account = await OpenAsync(client);

        var response = await client.PostAsJsonAsync($"/api/admin/accounts/{account.Id}/deposit", new { amount });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Balance_ShowsOneTotalPerCurrency()
    {
        var client = api.ClientFor(Guid.NewGuid());
        foreach (var (currency, amount) in new[] { ("EUR", 100m), ("EUR", 50m), ("USD", 20m) })
        {
            var account = await OpenAsync(client, currency);
            await client.PostAsJsonAsync($"/api/admin/accounts/{account.Id}/deposit", new { amount });
        }

        var balances = await client.GetFromJsonAsync<List<JsonElement>>("/api/accounts/balance");

        Assert.Equal([("EUR", 150m), ("USD", 20m)],
            balances!.Select(b => (b.GetProperty("currency").GetString()!, b.GetProperty("balance").GetDecimal())));
    }

    [Fact]
    public async Task Transactions_SupportSkipAndTake()
    {
        var client = api.ClientFor(Guid.NewGuid());
        var account = await OpenAsync(client);
        foreach (var amount in new[] { 1m, 2m, 3m })
        {
            await client.PostAsJsonAsync($"/api/admin/accounts/{account.Id}/deposit", new { amount });
        }

        var page = await client.GetFromJsonAsync<List<JsonElement>>($"/api/accounts/{account.Id}/transactions?skip=1&take=1");

        Assert.Equal(2m, Assert.Single(page!).GetProperty("amount").GetDecimal());

        var newest = await client.GetFromJsonAsync<List<JsonElement>>($"/api/accounts/{account.Id}/transactions?take=2&newestFirst=true");

        Assert.Equal([3m, 2m], newest!.Select(t => t.GetProperty("amount").GetDecimal()));
    }

    [Fact]
    public async Task Transactions_OfSomeoneElsesAccount_Is403()
    {
        var account = await OpenAsync(api.ClientFor(Guid.NewGuid()));

        var response = await api.ClientFor(Guid.NewGuid()).GetAsync($"/api/accounts/{account.Id}/transactions");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task WithoutAUser_Is401(string method)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), "/api/accounts")
        {
            Content = method == "POST" ? JsonContent.Create(new { currency = "EUR" }) : null,
        };

        var response = await api.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
