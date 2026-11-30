using System.Net;
using System.Net.Http.Json;
using EuroGlobe.Accounts.Domain;
using EuroGlobe.Contracts.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EuroGlobe.Accounts.Tests.Api;

public sealed class AccountsApi : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:EuroGlobe", "");
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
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
