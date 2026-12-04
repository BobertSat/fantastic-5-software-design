using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Mortgages.Tests.Api;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>SCR-06 → SCR-07 through the real API and database (ADR-M006, M007, M015, M020).</summary>
[Collection(PostgresCollection.Name)]
public sealed class ApplicationEndpointTests(PostgresFixture postgres)
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111"); // mock credit score 624
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private async Task<MortgagesDbApi> ApiAsync(params (string Key, string Value)[] settings) =>
        new(await postgres.CreateDatabaseAsync(), settings);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    // --- Happy path ---

    [Fact]
    public async Task Apply_ValidApplication_Returns201ApprovedWithScoring()
    {
        await using var api = await ApiAsync();
        var account = api.Accounts.AddAccount(UserA);

        var response = await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(account));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        var id = body.GetProperty("id").GetGuid();
        Assert.EndsWith($"/api/mortgages/{id}", response.Headers.Location!.ToString());
        Assert.Equal("Approved", body.GetProperty("state").GetString());
        Assert.Equal((200_000m, 300, 200_000m), (body.GetProperty("amount").GetDecimal(), body.GetProperty("termMonths").GetInt32(), body.GetProperty("remainingPrincipal").GetDecimal()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("rateType").ValueKind);
        Assert.Equal(account, body.GetProperty("accountId").GetGuid());
        Assert.Equal(MortgagesDbApi.Start, body.GetProperty("createdAt").GetDateTimeOffset());

        var scoring = body.GetProperty("scoring");
        Assert.True(scoring.GetProperty("approved").GetBoolean());
        Assert.Equal(624, scoring.GetProperty("creditScore").GetInt32());
        Assert.Equal(0.275481m, scoring.GetProperty("dtiRatio").GetDecimal());
        Assert.Equal(0.8m, scoring.GetProperty("ltvRatio").GetDecimal());
        Assert.Equal(["CreditBureau", "DTI", "LTV", "StressTest"], scoring.GetProperty("rules").EnumerateArray().Select(r => r.GetProperty("name").GetString()));
        Assert.Empty(scoring.GetProperty("rejectionReasons").EnumerateArray());
    }

    [Fact]
    public async Task Apply_Approved_IsStoredWithHistoryAndAuditTrail()
    {
        await using var api = await ApiAsync();
        var account = api.Accounts.AddAccount(UserA);
        var id = (await JsonAsync(await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(account)))).GetProperty("id").GetGuid();
        var client = api.ClientFor(UserA);

        var stored = await client.GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}");
        var history = (await client.GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray().ToList();

        Assert.Equal("Approved", stored.GetProperty("state").GetString());
        Assert.Equal(2, history.Count);
        Assert.Equal(JsonValueKind.Null, history[0].GetProperty("from").ValueKind);
        Assert.Equal(("UnderReview", $"user:{UserA}"), (history[0].GetProperty("to").GetString(), history[0].GetProperty("actor").GetString()));
        Assert.Equal(("UnderReview", "Approved", "system", "Automatic scoring passed"),
            (history[1].GetProperty("from").GetString(), history[1].GetProperty("to").GetString(), history[1].GetProperty("actor").GetString(), history[1].GetProperty("reason").GetString()));

        var audit = api.Audit.Entries.Where(e => e.Action == "MORTGAGE_STATE_CHANGED").ToList();
        Assert.Equal(2, audit.Count);
        Assert.All(audit, e => Assert.Equal((UserA, "Mortgage", id.ToString()), (e.UserId!.Value, e.EntityType, e.EntityId)));
        Assert.Contains("\"to\":\"Approved\"", audit[1].Details);
    }

    [Fact]
    public async Task Apply_DtiTooHigh_Returns201RejectedWithReasons()
    {
        await using var api = await ApiAsync();
        var body = MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA));
        body["netMonthlyIncome"] = 2_000m;

        var response = await api.ApplyAsync(UserA, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await JsonAsync(response);
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal("Rejected", json.GetProperty("state").GetString());
        Assert.StartsWith("Debt-to-income ratio", Assert.Single(json.GetProperty("rejectionReasons").EnumerateArray()).GetString());

        var scoring = await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/scoring");
        Assert.False(scoring.GetProperty("approved").GetBoolean());
        Assert.False(scoring.GetProperty("rules").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "DTI").GetProperty("passed").GetBoolean());
        var history = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray().ToList();
        Assert.Equal(("Rejected", "Automatic scoring failed"), (history[1].GetProperty("to").GetString(), history[1].GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task Apply_BlockedByCreditBureau_IsRejected()
    {
        await using var api = await ApiAsync(("Mortgages:CreditBureau:BlockedUserIds:0", UserB.ToString()));

        var json = await JsonAsync(await api.ApplyAsync(UserB, MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserB))));

        Assert.Equal("Rejected", json.GetProperty("state").GetString());
        Assert.Equal(450, json.GetProperty("scoring").GetProperty("creditScore").GetInt32());
    }

    [Fact]
    public async Task Apply_SpecRateTypeField_IsIgnoredBecauseTheRateIsChosenLater()
    {
        await using var api = await ApiAsync();
        var body = MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA));
        body["rate_type"] = "fixed";
        body["rateType"] = "Fixed";

        var json = await JsonAsync(await api.ApplyAsync(UserA, body));

        Assert.Equal("Approved", json.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("rateType").ValueKind);
    }

    // --- 400 / 401 / 403 / 422 ---

    public static TheoryData<string, object?, string> InvalidFields => new()
    {
        { "creditCheckConsent", false, "creditCheckConsent" },
        { "downPayment", 60_000m, "amount" },                 // 200,000 + 60,000 ≠ 250,000
        { "amount", 5_000m, "amount" },                       // below MinAmount
        { "termMonths", 12, "termMonths" },
        { "purpose", null, "purpose" },
        { "accountId", null, "accountId" },
        { "incomeProofDocumentRef", "   ", "incomeProofDocumentRef" },
        { "incomeProofDocumentRef", new string('x', 501), "incomeProofDocumentRef" },
        { "netMonthlyIncome", 0m, "netMonthlyIncome" },
        { "existingMonthlyDebt", -1m, "existingMonthlyDebt" },
        { "downPayment", 50_000.005m, "downPayment" },
        { "propertyValue", 0m, "propertyValue" },
    };

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task Apply_InvalidField_Returns400NamingItAndStoresNothing(string field, object? value, string errorKey)
    {
        await using var api = await ApiAsync();
        var body = MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA));
        if (value is null)
        {
            body.Remove(field);
        }
        else
        {
            body[field] = value;
        }

        var response = await api.ApplyAsync(UserA, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await MortgagesApi.ReadProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty(errorKey, out _), $"Expected an error for '{errorKey}'.");
        Assert.Empty((await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>("/api/mortgages")).EnumerateArray());
    }

    [Fact]
    public async Task Apply_SeveralInvalidFields_ReportsAllOfThem()
    {
        await using var api = await ApiAsync();
        var body = MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA));
        body["creditCheckConsent"] = false;
        body["termMonths"] = 1;
        body.Remove("purpose");

        var errors = (await MortgagesApi.ReadProblemAsync(await api.ApplyAsync(UserA, body))).GetProperty("errors");

        Assert.Equal(["creditCheckConsent", "purpose", "termMonths"], errors.EnumerateObject().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task Apply_KycNotVerified_Returns422AndStoresNothing()
    {
        await using var api = await ApiAsync();
        api.Kyc.Verified = false;

        var response = await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("KYC_NOT_VERIFIED", (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString());
        Assert.Empty((await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>("/api/mortgages")).EnumerateArray());
        Assert.Empty(api.Audit.Entries);
    }

    [Fact]
    public async Task Apply_SomeoneElsesAccount_Returns403()
    {
        await using var api = await ApiAsync();

        var response = await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserB)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("FORBIDDEN", (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("Blocked", "EUR", "ACCOUNT_NOT_ACTIVE")]
    [InlineData("Closed", "EUR", "ACCOUNT_NOT_ACTIVE")]
    [InlineData("Active", "USD", "ACCOUNT_CURRENCY_NOT_SUPPORTED")]
    public async Task Apply_UnusableAccount_Returns422(string status, string currency, string code)
    {
        await using var api = await ApiAsync();

        var response = await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA, status, currency)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(code, (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Apply_NoUser_Returns401()
    {
        await using var api = await ApiAsync();

        var response = await api.CreateClient().PostAsJsonAsync("/api/mortgages", MortgagesDbApi.ValidApplication(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // --- Reading ---

    [Fact]
    public async Task List_ReturnsOnlyOwnMortgagesNewestFirst()
    {
        await using var api = await ApiAsync();
        var accountA = api.Accounts.AddAccount(UserA);
        var first = (await JsonAsync(await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(accountA)))).GetProperty("id").GetGuid();
        api.Clock.UtcNow = MortgagesDbApi.Start.AddHours(1);
        var second = (await JsonAsync(await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(accountA)))).GetProperty("id").GetGuid();
        await api.ApplyAsync(UserB, MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserB)));

        var mine = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>("/api/mortgages")).EnumerateArray().ToList();

        Assert.Equal([second, first], mine.Select(m => m.GetProperty("id").GetGuid()));
        Assert.Equal("Approved", mine[0].GetProperty("state").GetString());
        Assert.Equal(200_000m, mine[0].GetProperty("amount").GetDecimal());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/scoring")]
    [InlineData("/history")]
    public async Task Read_SomeoneElsesMortgage_Returns403(string suffix)
    {
        await using var api = await ApiAsync();
        var id = (await JsonAsync(await api.ApplyAsync(UserA, MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA))))).GetProperty("id").GetGuid();

        var response = await api.ClientFor(UserB).GetAsync($"/api/mortgages/{id}{suffix}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/scoring")]
    [InlineData("/history")]
    public async Task Read_UnknownMortgage_Returns404(string suffix)
    {
        await using var api = await ApiAsync();

        var response = await api.ClientFor(UserA).GetAsync($"/api/mortgages/{Guid.NewGuid()}{suffix}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("MORTGAGE_NOT_FOUND", (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString());
    }
}
