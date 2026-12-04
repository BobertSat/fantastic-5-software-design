using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;

namespace EuroGlobe.Accounts.Tests.Api;

public class TransferEndpointTests(AccountsApi api) : IClassFixture<AccountsApi>
{
    private const string ExternalIban = "DE89370400440532013000";

    private async Task<(HttpClient Client, AccountSummary Account)> FundedAsync(decimal funds, string currency = "EUR")
    {
        var client = api.ClientFor(Guid.NewGuid());
        var account = (await (await client.PostAsJsonAsync("/api/accounts", new { currency })).Content.ReadFromJsonAsync<AccountSummary>())!;
        if (funds > 0)
        {
            await client.PostAsJsonAsync($"/api/admin/accounts/{account.Id}/deposit", new { amount = funds });
        }

        return (client, account);
    }

    private static Task<HttpResponseMessage> TransferAsync(HttpClient client, Guid from, string toIban, decimal amount,
        string currency = "EUR", string totpCode = "123456")
        => client.PostAsJsonAsync($"/api/accounts/{from}/transfers", new { toIban, amount, currency, totpCode });

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Transfer_ToAnotherCustomer_MovesTheMoney()
    {
        var (alice, from) = await FundedAsync(100m);
        var (bob, to) = await FundedAsync(0m);

        var response = await TransferAsync(alice, from.Id, to.Iban, 30m);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Equal("completed", result.GetProperty("status").GetString());
        Assert.NotEqual(Guid.Empty, result.GetProperty("transferId").GetGuid());
        Assert.Equal(70m, (await alice.GetFromJsonAsync<AccountSummary>($"/api/accounts/{from.Id}"))!.Balance);
        Assert.Equal(30m, (await bob.GetFromJsonAsync<AccountSummary>($"/api/accounts/{to.Id}"))!.Balance);
    }

    [Fact]
    public async Task Transfer_FromSomeoneElsesAccount_Is403()
    {
        var (_, victim) = await FundedAsync(100m);
        var (thief, _) = await FundedAsync(0m);

        var response = await TransferAsync(thief, victim.Id, ExternalIban, 10m);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Transfer_FromUnknownAccount_Is404()
    {
        var response = await TransferAsync(api.ClientFor(Guid.NewGuid()), Guid.NewGuid(), ExternalIban, 10m);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Transfer_WithoutKyc_Is422()
    {
        var (client, account) = await FundedAsync(100m);
        api.Kyc.Unverified.Add(account.OwnerId);

        await AssertProblemAsync(await TransferAsync(client, account.Id, ExternalIban, 10m), HttpStatusCode.UnprocessableEntity, "KYC_NOT_VERIFIED");
    }

    [Fact]
    public async Task Transfer_MoreThanTheBalance_Is422InsufficientFunds()
    {
        var (client, account) = await FundedAsync(10m);

        await AssertProblemAsync(await TransferAsync(client, account.Id, ExternalIban, 10.01m), HttpStatusCode.UnprocessableEntity, "INSUFFICIENT_FUNDS");
    }

    [Fact]
    public async Task Transfer_WithAWrongTotp_Is403()
    {
        var (client, account) = await FundedAsync(100m);

        await AssertProblemAsync(await TransferAsync(client, account.Id, ExternalIban, 10m, totpCode: "abc123"), HttpStatusCode.Forbidden, "TRANSFER_FORBIDDEN");
    }

    [Theory]
    [InlineData("NOT-AN-IBAN", "EUR", "123456")]
    [InlineData(ExternalIban, "EUR", "")]
    public async Task Transfer_WithInvalidData_Is400(string toIban, string currency, string totpCode)
    {
        var (client, account) = await FundedAsync(100m);

        await AssertProblemAsync(await TransferAsync(client, account.Id, toIban, 10m, currency, totpCode), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task SepaTransfer_InUsd_Is422Rejected()
    {
        var (client, account) = await FundedAsync(100m, "USD");

        await AssertProblemAsync(await TransferAsync(client, account.Id, ExternalIban, 10m, "USD"), HttpStatusCode.UnprocessableEntity, "TRANSFER_REJECTED");
    }
}
