using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Time;
using EuroGlobe.Leasing.Persistence;
using EuroGlobe.Leasing.Tests.Postgres;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Leasing.Tests.Api;

[Collection(PostgresCollection.Name)]
public sealed class LeasingApiTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeAccountService _accounts = new();
    private readonly FakeScaService _sca = new();
    private readonly FakeAuditLog _audit = new();
    private readonly FakeKycStatusService _kyc = new();
    private readonly Guid _user = Guid.NewGuid();
    private readonly Guid _unverifiedUser = Guid.NewGuid();
    private ApiFactory _api = null!;
    private HttpClient _client = null!;
    private Guid _account;
    private string _connectionString = "";

    public async Task InitializeAsync()
    {
        var connectionString = _connectionString = await postgres.CreateDatabaseAsync();
        _api = new ApiFactory(
            connectionString,
            services =>
            {
                services.AddSingleton<IAccountService>(_accounts);
                services.AddSingleton<IScaService>(_sca);
                services.AddSingleton<IAuditLog>(_audit);
                services.AddSingleton<IClock>(new FakeClock(Now));
                services.AddSingleton<IKycStatusService>(_kyc);
            });
        _kyc.Verify(_user);
        _client = _api.CreateClient();
        _client.DefaultRequestHeaders.Add(TestHeaderCurrentUser.HeaderName, _user.ToString());
        _account = _accounts.AddAccount(_user, 10_000m);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    private object Quote(Guid? vehicleId = null, int termMonths = 36) => new
    {
        vehicleId = vehicleId ?? VehicleSeed.AudiQ4Id,
        accountId = _account,
        termMonths,
        annualKm = 20_000,
        downPayment = 5_620m,
        insurance = "FullKasko",
        extendedWarranty = false,
        travelCoverage = false,
    };

    private async Task<Guid> CreateAsync(Guid? vehicleId = null)
    {
        var response = await _client.PostAsJsonAsync("/api/leasing", Quote(vehicleId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> ApproveAsync(Guid id, string code = FakeScaService.ValidCode) =>
        _client.PostAsJsonAsync($"/api/leasing/{id}/approve", new { totpCode = code });

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await ApiFactory.ReadProblemAsync(response);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        return problem;
    }

    [Fact]
    public async Task GetVehicles_ReturnsTheCatalogInCamelCase()
    {
        var vehicles = await _client.GetFromJsonAsync<JsonElement>("/api/leasing/vehicles");

        Assert.Equal(4, vehicles.GetArrayLength());
        var audi = vehicles.EnumerateArray().Single(v => v.GetProperty("model").GetString() == "Audi Q4 45 e-tron");
        Assert.Equal(56_200m, audi.GetProperty("price").GetDecimal());
        Assert.Equal("Audi Vilnius", audi.GetProperty("dealerName").GetString());
    }

    [Fact]
    public async Task PostQuote_SpecExample_Returns201WithLocationAndDraft()
    {
        var response = await _client.PostAsJsonAsync("/api/leasing", Quote());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetGuid();
        Assert.EndsWith($"/api/leasing/{id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Draft", body.GetProperty("status").GetString());
        Assert.Equal(428.42m, body.GetProperty("monthlyFee").GetDecimal());
        Assert.Equal("FullKasko", body.GetProperty("insurance").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("nextBillingDate").ValueKind);
    }

    [Fact]
    public async Task PostQuote_WithoutUserHeader_Is401()
    {
        _client.DefaultRequestHeaders.Remove(TestHeaderCurrentUser.HeaderName);

        await AssertProblemAsync(await _client.PostAsJsonAsync("/api/leasing", Quote()), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task OldXUserIdHeader_WithoutLogin_Is401()
    {
        // The leasing placeholder trusted this header in every environment; the shared current user only reads the login token.
        await using var api = new ApiFactory(_connectionString, services => services.AddSingleton<IAccountService>(_accounts)) { UseTestUser = false };
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", _user.ToString());

        await AssertProblemAsync(await client.PostAsJsonAsync("/api/leasing", Quote()), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        await AssertProblemAsync(await client.GetAsync("/api/leasing"), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task PostQuote_InvalidTerm_Is400WithFieldErrors()
    {
        var response = await _client.PostAsJsonAsync("/api/leasing", Quote(termMonths: 12));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "LEASING_VALIDATION");
        Assert.Equal("Must be one of 24, 36, 48 months.", problem.GetProperty("errors").GetProperty("termMonths")[0].GetString());
    }

    [Fact]
    public async Task PostQuote_MalformedBody_Is400WithTheSameCode()
    {
        var json = new StringContent("""{ "vehicleId": "x", "insurance": "Gold" }""", Encoding.UTF8, "application/json");

        await AssertProblemAsync(await _client.PostAsync("/api/leasing", json), HttpStatusCode.BadRequest, "LEASING_VALIDATION");
    }

    [Fact]
    public async Task PostQuote_UnknownVehicle_Is404()
    {
        await AssertProblemAsync(await _client.PostAsJsonAsync("/api/leasing", Quote(Guid.NewGuid())), HttpStatusCode.NotFound, "VEHICLE_NOT_FOUND");
    }

    [Fact]
    public async Task PostQuote_UnverifiedUser_Is422()
    {
        _client.DefaultRequestHeaders.Remove(TestHeaderCurrentUser.HeaderName);
        _client.DefaultRequestHeaders.Add(TestHeaderCurrentUser.HeaderName, _unverifiedUser.ToString());

        await AssertProblemAsync(await _client.PostAsJsonAsync("/api/leasing", Quote()), (HttpStatusCode)422, "KYC_INCOMPLETE");
    }

    [Fact]
    public async Task Approve_Audi_IsActive_AndTheDownPaymentAndFirstFeeAreTaken()
    {
        var id = await CreateAsync();

        var response = await ApproveAsync(id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(id, body.GetProperty("id").GetGuid());
        Assert.Equal("Active", body.GetProperty("status").GetString());
        Assert.Equal(428.42m, body.GetProperty("monthlyFee").GetDecimal());
        Assert.Equal("2026-12-29", body.GetProperty("nextBillingDate").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("rejectionReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("failedCheck").ValueKind);
        Assert.Equal(10_000m - 5_620m - 428.42m, _accounts.BalanceOf(_account));
    }

    [Fact]
    public async Task Approve_BalanceBelowDownPayment_IsRejectedWithItsReason()
    {
        _accounts.SetBalance(_account, 1_000m);
        var id = await CreateAsync();

        var response = await ApproveAsync(id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Rejected", body.GetProperty("status").GetString());
        Assert.Equal("Insufficient balance for the down payment and first payment", body.GetProperty("rejectionReason").GetString());
        Assert.Equal("Balance", body.GetProperty("failedCheck").GetString());
        Assert.Empty(_accounts.Debits);
    }

    [Theory]
    [InlineData("porsche", "Insurer declined: vehicle value above insurable limit", "Insurance")]
    [InlineData("vw", "Dealer: vehicle not available", "Dealer")]
    public async Task Approve_DemoCarThatAPartnerRefuses_IsRejectedWithItsReasonAndCheck(string car, string reason, string check)
    {
        _accounts.SetBalance(_account, 10_000m);
        var id = await CreateAsync(car == "porsche" ? VehicleSeed.PorscheTaycanId : VehicleSeed.VolkswagenId4Id);

        var response = await ApproveAsync(id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Rejected", body.GetProperty("status").GetString());
        Assert.Equal(reason, body.GetProperty("rejectionReason").GetString());
        Assert.Equal(check, body.GetProperty("failedCheck").GetString());
        var stored = await _client.GetFromJsonAsync<JsonElement>($"/api/leasing/{id}");
        Assert.Equal((reason, check), (stored.GetProperty("rejectionReason").GetString(), stored.GetProperty("failedCheck").GetString()));
        Assert.Empty(_accounts.Debits);
    }

    [Fact]
    public async Task Approve_WrongCode_Is403AndNoMoneyIsTaken()
    {
        var id = await CreateAsync();

        await AssertProblemAsync(await ApproveAsync(id, "000000"), HttpStatusCode.Forbidden, "INVALID_TOTP");
        Assert.Empty(_accounts.Debits);
    }

    [Fact]
    public async Task Approve_Twice_IsConflict()
    {
        var id = await CreateAsync();
        await ApproveAsync(id);

        await AssertProblemAsync(await ApproveAsync(id), HttpStatusCode.Conflict, "INVALID_LEASING_STATE");
        Assert.Single(_accounts.Debits);
    }

    [Fact]
    public async Task Approve_DebitFails_Is422AndStaysDraft()
    {
        var id = await CreateAsync();
        _accounts.DebitFailure = new AccountOperationException(AccountOperationException.TransferRejected, "Refused.");

        await AssertProblemAsync(await ApproveAsync(id), (HttpStatusCode)422, "PAYMENT_FAILED");
        var contract = await _client.GetFromJsonAsync<JsonElement>($"/api/leasing/{id}");
        Assert.Equal("Draft", contract.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Approve_NotEnoughMoneyAtDebit_Is422InsufficientFunds()
    {
        var id = await CreateAsync();
        _accounts.DebitFailure = new AccountOperationException(AccountOperationException.InsufficientFunds, "Insufficient funds.");

        await AssertProblemAsync(await ApproveAsync(id), (HttpStatusCode)422, "INSUFFICIENT_FUNDS");
    }

    [Fact]
    public async Task PostQuote_FromAVaultAccount_Is422NotEligible()
    {
        var vaultAccount = _accounts.AddAccount(_user, 10_000m, type: "Group");
        var body = new
        {
            vehicleId = VehicleSeed.AudiQ4Id, accountId = vaultAccount, termMonths = 36, annualKm = 20_000,
            downPayment = 5_620m, insurance = "FullKasko", extendedWarranty = false, travelCoverage = false,
        };

        await AssertProblemAsync(await _client.PostAsJsonAsync("/api/leasing", body), (HttpStatusCode)422, "ACCOUNT_NOT_ELIGIBLE");
    }

    [Fact]
    public async Task GetMine_AndGetById_ReturnOnlyMyContracts()
    {
        var id = await CreateAsync();

        var mine = await _client.GetFromJsonAsync<JsonElement>("/api/leasing");
        var one = await _client.GetFromJsonAsync<JsonElement>($"/api/leasing/{id}");

        Assert.Equal(id, Assert.Single(mine.EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(id, one.GetProperty("id").GetGuid());

        _client.DefaultRequestHeaders.Remove(TestHeaderCurrentUser.HeaderName);
        _client.DefaultRequestHeaders.Add(TestHeaderCurrentUser.HeaderName, Guid.NewGuid().ToString());
        Assert.Equal(0, (await _client.GetFromJsonAsync<JsonElement>("/api/leasing")).GetArrayLength());
        await AssertProblemAsync(await _client.GetAsync($"/api/leasing/{id}"), HttpStatusCode.NotFound, "LEASING_NOT_FOUND");
    }

    [Fact]
    public async Task Audit_RecordsQuoteAndApproval()
    {
        var id = await CreateAsync();
        await ApproveAsync(id);

        Assert.Equal(new[] { "LEASING_QUOTE_CREATED", "LEASING_APPROVED" },
            _audit.Entries.Where(e => e.EntityId == id.ToString()).Select(e => e.Action));
    }
}
