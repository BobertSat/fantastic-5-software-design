using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Mortgages.Tests.Api;
using EuroGlobe.Mortgages.Tests.Fakes;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>SCR-08 → SCR-09 → SCR-10 through the real API and database (ADR-M013, ADR-M016, ADR-M020).</summary>
[Collection(PostgresCollection.Name)]
public sealed class SigningEndpointTests(PostgresFixture postgres)
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private async Task<MortgagesDbApi> ApiAsync() => new(await postgres.CreateDatabaseAsync());

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString();

    // --- Rate decision (SCR-08) ---

    [Theory]
    [InlineData("Fixed", 0.0365, 1_017.41, 105_222.16)]
    [InlineData("Variable", 0.0415, 1_072.31, 121_692.17)]
    public async Task DecideRate_Approved_Returns200WithPaymentAndTotals(string rateType, double rate, double payment, double interest)
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        var response = await api.DecideRateAsync(UserA, id, rateType);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal((rateType, "Approved"), (body.GetProperty("rateType").GetString(), body.GetProperty("state").GetString()));
        Assert.Equal(((decimal)rate, (decimal)payment, (decimal)interest, 200_000m + (decimal)interest),
            (body.GetProperty("annualRate").GetDecimal(), body.GetProperty("monthlyPayment").GetDecimal(),
             body.GetProperty("totalInterest").GetDecimal(), body.GetProperty("totalCost").GetDecimal()));
        Assert.Equal(rateType == "Variable" ? JsonValueKind.Number : JsonValueKind.Null, body.GetProperty("euribor").ValueKind);
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_RATE_SELECTED");
    }

    [Fact]
    public async Task DecideRate_Again_ReplacesTheChoice()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        await api.DecideRateAsync(UserA, id, "Variable");
        await api.DecideRateAsync(UserA, id, "Fixed");

        var details = await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}");
        Assert.Equal(("Fixed", 1_017.41m), (details.GetProperty("rateType").GetString(), details.GetProperty("monthlyPayment").GetDecimal()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task DecideRate_MissingRateType_Returns400(string? rateType)
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        var response = await api.ClientFor(UserA).PostAsJsonAsync($"/api/mortgages/{id}/rate-decision", rateType is null ? new { } : (object)new { rateType });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DecideRate_RejectedApplication_Returns409()
    {
        await using var api = await ApiAsync();
        var body = MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA));
        body["netMonthlyIncome"] = 2_000m;
        var id = (await JsonAsync(await api.ApplyAsync(UserA, body))).GetProperty("id").GetGuid();

        var response = await api.DecideRateAsync(UserA, id, "Fixed");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("INVALID_MORTGAGE_STATE", await CodeAsync(response));
    }

    [Fact]
    public async Task DecideRate_SomeoneElsesMortgage_Returns403()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        Assert.Equal(HttpStatusCode.Forbidden, (await api.DecideRateAsync(UserB, id, "Fixed")).StatusCode);
    }

    // --- Signing (SCR-09) ---

    [Fact]
    public async Task Sign_ValidCode_ActivatesDisbursesAndCreatesSchedule()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ApprovedMortgageAsync(UserA);
        await api.DecideRateAsync(UserA, id, "Fixed");

        var response = await api.SignAsync(UserA, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("Active", body.GetProperty("state").GetString());
        Assert.Equal(MortgagesDbApi.Start, body.GetProperty("signedAt").GetDateTimeOffset());
        Assert.Equal(MortgagesDbApi.Start, body.GetProperty("disbursedAt").GetDateTimeOffset());
        Assert.Equal("2026-12-28", body.GetProperty("nextDueDate").GetString()); // signed 30 Nov → day clamped to 28
        Assert.False(body.GetProperty("isSubscribedToEuribor").GetBoolean());

        Assert.Equal(200_000m, api.Accounts.BalanceOf(account));
        var credit = Assert.Single(api.Accounts.Ledger);
        Assert.Equal((account, 200_000m, $"Mortgage disbursement {id}"), (credit.AccountId, credit.Amount, credit.Description));
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_DISBURSED");
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_STATE_CHANGED" && e.Details!.Contains("\"to\":\"Active\""));

        var history = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray().ToList();
        Assert.Equal(("Approved", "Active", $"user:{UserA}"),
            (history[^1].GetProperty("from").GetString(), history[^1].GetProperty("to").GetString(), history[^1].GetProperty("actor").GetString()));
    }

    [Fact]
    public async Task Schedule_AfterSigning_MatchesOracleAndRepaysExactlyThePrincipal()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Fixed");

        var rows = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/schedule")).EnumerateArray().ToList();

        Assert.Equal(300, rows.Count);
        Assert.Equal(Enumerable.Range(1, 300), rows.Select(r => r.GetProperty("seq").GetInt32()));
        Assert.Equal(("2026-12-28", "2027-01-28", "2051-11-28"),
            (rows[0].GetProperty("dueDate").GetString(), rows[1].GetProperty("dueDate").GetString(), rows[^1].GetProperty("dueDate").GetString()));
        Assert.Equal((608.33m, 409.08m, 1_017.41m), (rows[0].GetProperty("interestPart").GetDecimal(), rows[0].GetProperty("principalPart").GetDecimal(), rows[0].GetProperty("amount").GetDecimal()));
        Assert.Equal(1_016.57m, rows[^1].GetProperty("amount").GetDecimal());
        Assert.Equal(200_000m, rows.Sum(r => r.GetProperty("principalPart").GetDecimal()));
        Assert.Equal(105_222.16m, rows.Sum(r => r.GetProperty("interestPart").GetDecimal()));
        Assert.All(rows, r => Assert.Equal("Scheduled", r.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Sign_Variable_SubscribesToEuribor()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Variable");

        var details = await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}");

        Assert.True(details.GetProperty("isSubscribedToEuribor").GetBoolean());
        Assert.Equal(1_072.31m, details.GetProperty("monthlyPayment").GetDecimal());
    }

    [Fact]
    public async Task Sign_WithoutChosenRate_Returns409WithoutAskingForTheCode()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        var response = await api.SignAsync(UserA, id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, api.Sca.Calls);
        Assert.Empty(api.Accounts.Ledger);
    }

    [Fact]
    public async Task Sign_WrongCode_Returns422AndChangesNothing()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ApprovedMortgageAsync(UserA);
        await api.DecideRateAsync(UserA, id, "Fixed");

        var response = await api.SignAsync(UserA, id, "000000");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("SCA_FAILED", await CodeAsync(response));
        await AssertStillApprovedAsync(api, id, account);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task Sign_MissingCode_Returns400(string? code)
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);
        await api.DecideRateAsync(UserA, id, "Fixed");

        var response = await api.SignAsync(UserA, id, code);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, api.Sca.Calls);
    }

    [Fact]
    public async Task Sign_CreditFails_Returns422AndRollsEverythingBack()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ApprovedMortgageAsync(UserA);
        await api.DecideRateAsync(UserA, id, "Fixed");
        api.Accounts.FailNextCreditWith = "ACCOUNT_NOT_ACTIVE";

        var response = await api.SignAsync(UserA, id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("ACCOUNT_NOT_ACTIVE", await CodeAsync(response));
        await AssertStillApprovedAsync(api, id, account);
    }

    [Fact]
    public async Task Sign_CommitFailsAfterCredit_ReversesTheMoneyAndChangesNothing()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ApprovedMortgageAsync(UserA);
        await api.DecideRateAsync(UserA, id, "Fixed");
        api.Commits.FailNextCommit = true;

        var response = await api.SignAsync(UserA, id);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal([200_000m, -200_000m], api.Accounts.Ledger.Select(l => l.Amount));
        Assert.Equal($"Reversal of mortgage disbursement {id}", api.Accounts.Ledger[1].Description);
        Assert.Equal(0m, api.Accounts.BalanceOf(account));
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_COMPENSATION");
        Assert.DoesNotContain(api.Audit.Entries, e => e.Action == "MORTGAGE_DISBURSED");
        var details = await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}");
        Assert.Equal("Approved", details.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Sign_Twice_SecondReturns409AndPaysOnce()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);

        var again = await api.SignAsync(UserA, id);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(200_000m, api.Accounts.BalanceOf(account));
    }

    [Fact]
    public async Task Sign_SomeoneElsesMortgage_Returns403()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);
        await api.DecideRateAsync(UserA, id, "Fixed");

        Assert.Equal(HttpStatusCode.Forbidden, (await api.SignAsync(UserB, id)).StatusCode);
    }

    // --- Schedule (SCR-10) ---

    [Fact]
    public async Task Schedule_BeforeSigning_IsEmpty()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        Assert.Empty((await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/schedule")).EnumerateArray());
    }

    [Fact]
    public async Task Schedule_SomeoneElsesOrUnknown_Returns403Or404()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        Assert.Equal(HttpStatusCode.Forbidden, (await api.ClientFor(UserB).GetAsync($"/api/mortgages/{id}/schedule")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.ClientFor(UserA).GetAsync($"/api/mortgages/{Guid.NewGuid()}/schedule")).StatusCode);
    }

    private static async Task AssertStillApprovedAsync(MortgagesDbApi api, Guid id, Guid account)
    {
        var details = await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}");
        Assert.Equal("Approved", details.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("signedAt").ValueKind);
        Assert.Empty((await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/schedule")).EnumerateArray());
        Assert.Equal(0m, api.Accounts.BalanceOf(account));
        var history = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray();
        Assert.DoesNotContain(history, h => h.GetProperty("to").GetString() == "Active");
    }
}
