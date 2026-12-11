using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EuroGlobe.Vaults.Tests.Postgres;
using EuroGlobe.Vaults.Tests.TestDoubles;

namespace EuroGlobe.Vaults.Tests.Api;

[Collection(PostgresCollection.Name)]
public sealed class WithdrawalsApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Totp = FakeScaService.ValidCode;
    private readonly Guid _jonas = Guid.NewGuid();
    private readonly Guid _laura = Guid.NewGuid();
    private readonly Guid _tomas = Guid.NewGuid();
    private ApiFactory _api = null!;
    private Guid _vaultId;

    public async Task InitializeAsync()
    {
        _api = new ApiFactory(await postgres.CreateDatabaseAsync());
        var created = await (await As(_jonas).PostAsJsonAsync("/api/vaults", new { name = "Flat Vilnius Rent", currency = "EUR", members = new[] { _laura, _tomas } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        _vaultId = created.GetProperty("id").GetGuid();
        await As(_laura).PostAsync($"/api/vaults/{_vaultId}/invitations/accept", null);
        await As(_tomas).PostAsync($"/api/vaults/{_vaultId}/invitations/accept", null);
        var iban = (await (await As(_jonas).PostAsync($"/api/vaults/{_vaultId}/finalize", null)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("iban").GetString()!;
        await _api.Gateway.Inner.DepositAsync(_api.Gateway.Inner.AccountIdOf(iban), 1_850m);
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private HttpClient As(Guid user) => _api.ClientFor(user);

    private string Withdrawals => $"/api/vaults/{_vaultId}/withdrawals";

    private Task<HttpResponseMessage> RequestAsync(Guid by, object? body = null) =>
        As(by).PostAsJsonAsync(Withdrawals, body ?? new { amount = 900m, toIban = "LT12 1000 0111 0100 1000", reason = "Nov 2026 rent", totpCode = Totp });

    private async Task<Guid> CreatedIdAsync() =>
        (await (await RequestAsync(_jonas)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> VoteAsync(Guid by, Guid id, string decision, string totp = Totp) =>
        As(by).PostAsJsonAsync($"{Withdrawals}/{id}/approve", new { decision, totpCode = totp });

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await ApiFactory.ReadProblemAsync(response)).GetProperty("code").GetString());
    }

    private async Task<decimal> AvailableAsync() =>
        (await As(_laura).GetFromJsonAsync<JsonElement>($"/api/vaults/{_vaultId}")).GetProperty("availableBalance").GetDecimal();

    [Fact]
    public async Task Post_Returns201_WithTheSpecShape()
    {
        var response = await RequestAsync(_jonas);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetGuid();
        Assert.EndsWith($"{Withdrawals}/{id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(("Pending", 1, 2), (body.GetProperty("status").GetString(), body.GetProperty("approvals").GetInt32(), body.GetProperty("required").GetInt32()));
        Assert.Equal(ApiFactory.Now.AddHours(24), body.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal(950m, await AvailableAsync());
    }

    [Fact]
    public async Task Approve_LowercaseDecisionAsInTheSpec_Executes()
    {
        var id = await CreatedIdAsync();

        var response = await VoteAsync(_laura, id, "approve");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Executed", 2, 2), (body.GetProperty("status").GetString(), body.GetProperty("approvals").GetInt32(), body.GetProperty("required").GetInt32()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("failureReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("failedStep").ValueKind);
        Assert.Equal(id, Assert.Single(_api.Gateway.Inner.Payouts).Reference);
    }

    [Fact]
    public async Task Reject_ByInitiator_CancelsAndReleases()
    {
        var id = await CreatedIdAsync();

        var body = await (await VoteAsync(_jonas, id, "Reject")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Rejected", body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("failedStep").ValueKind);
        Assert.Equal(1_850m, await AvailableAsync());
    }

    [Fact]
    public async Task Approve_PaymentRefused_NamesTheFailedStep_AlsoWhenReadLater()
    {
        var id = await CreatedIdAsync();
        _api.Gateway.Failing.Add("Transfer");

        var body = await (await VoteAsync(_laura, id, "Approve")).Content.ReadFromJsonAsync<JsonElement>();
        var stored = await As(_tomas).GetFromJsonAsync<JsonElement>($"{Withdrawals}/{id}");

        Assert.Equal(("Rejected", "Payment"), (body.GetProperty("status").GetString(), body.GetProperty("failedStep").GetString()));
        Assert.Equal("Payment", stored.GetProperty("failedStep").GetString());
        Assert.StartsWith("ExecutePaymentHandler:", stored.GetProperty("failureReason").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Errors_HaveTheirStatusAndCode()
    {
        var id = await CreatedIdAsync();
        var malformed = new StringContent("""{ "amount": "lots" }""", Encoding.UTF8, "application/json");

        await AssertProblemAsync(await As(_jonas).PostAsync(Withdrawals, malformed), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertProblemAsync(await RequestAsync(_jonas, new { amount = 1m, toIban = "LT00", reason = "x", totpCode = Totp }), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertProblemAsync(await As(_laura).PostAsJsonAsync($"{Withdrawals}/{id}/approve", new { totpCode = Totp }), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertProblemAsync(await _api.CreateClient().GetAsync(Withdrawals), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        await AssertProblemAsync(await VoteAsync(_laura, id, "Approve", "000000"), HttpStatusCode.Forbidden, "INVALID_TOTP");
        await AssertProblemAsync(await VoteAsync(Guid.NewGuid(), id, "Approve"), HttpStatusCode.NotFound, "VAULT_NOT_FOUND");
        await AssertProblemAsync(await As(_laura).GetAsync($"{Withdrawals}/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "WITHDRAWAL_NOT_FOUND");
        await AssertProblemAsync(await VoteAsync(_jonas, id, "Approve"), HttpStatusCode.Conflict, "ALREADY_VOTED");
        await AssertProblemAsync(await RequestAsync(_jonas, new { amount = 951m, toIban = "LT121000011101001000", reason = "x", totpCode = Totp }), (HttpStatusCode)422, "INSUFFICIENT_FUNDS");
    }

    [Fact]
    public async Task ListAndGet_ShowTheRequestWithItsVotes()
    {
        var id = await CreatedIdAsync();
        await VoteAsync(_laura, id, "Approve");

        var list = await As(_tomas).GetFromJsonAsync<JsonElement>(Withdrawals);
        var one = await As(_tomas).GetFromJsonAsync<JsonElement>($"{Withdrawals}/{id}");

        Assert.Equal(id, Assert.Single(list.EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(("Executed", "LT121000011101001000", 900m), (one.GetProperty("status").GetString(), one.GetProperty("toIban").GetString(), one.GetProperty("amount").GetDecimal()));
        Assert.Equal(new[] { "Approve", "Approve" }, one.GetProperty("votes").EnumerateArray().Select(v => v.GetProperty("decision").GetString()));
    }

    [Fact]
    public async Task FullFlow_Request_Approve_IsExecuted_AuditedAndNotified()
    {
        var id = await CreatedIdAsync();

        await VoteAsync(_laura, id, "Approve");

        Assert.Equal(950m, (await As(_jonas).GetFromJsonAsync<JsonElement>($"/api/vaults/{_vaultId}")).GetProperty("balance").GetDecimal());
        Assert.Equal(new[] { "VAULT_WITHDRAWAL_REQUESTED", "VAULT_WITHDRAWAL_APPROVED", "VAULT_WITHDRAWAL_EXECUTED" },
            _api.Audit.Actions.Where(a => a.StartsWith("VAULT_WITHDRAWAL", StringComparison.Ordinal)));
        Assert.Equal(new[] { "WithdrawalCreated", "WithdrawalExecuted" }, _api.Notifier.Sent.Select(n => n.Kind.ToString()));
    }
}
