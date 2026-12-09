using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Mortgages.Tests.Api;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>
/// SCR-10 early repayment through the API on PostgreSQL (ADR-M021). Signed at <see cref="MortgagesDbApi.Start"/>
/// (30 Nov 2026), so installment 1 is due on 28 Dec 2026; the €200,000 loan is paid into the account at signing.
/// Expected amounts come from the Python oracle.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class EarlyRepaymentTests(PostgresFixture postgres)
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset FirstDue = new(2026, 12, 28, 3, 0, 0, TimeSpan.Zero);

    // The jobs schema is needed when a test runs the repayment job.
    private async Task<MortgagesDbApi> ApiAsync() => new(await postgres.CreateDatabaseAsync(), ("Database:MigrateOnStartup", "true"));

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString();

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Preview_Fixed_ShowsBothOptionsAndChangesNothing()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);

        var preview = await OkAsync(await api.PreviewEarlyRepaymentAsync(UserA, id, "10000"));

        Assert.Equal((10_000m, 200_000m, 190_000m, 1_017.41m, 300, "2051-11-28", false),
            (preview.GetProperty("amount").GetDecimal(), preview.GetProperty("remainingPrincipal").GetDecimal(),
             preview.GetProperty("remainingPrincipalAfter").GetDecimal(), preview.GetProperty("currentMonthlyPayment").GetDecimal(),
             preview.GetProperty("currentRemainingTermMonths").GetInt32(), preview.GetProperty("currentLastDueDate").GetString(),
             preview.GetProperty("fullRepayment").GetBoolean()));
        var reduceTerm = preview.GetProperty("reduceTerm");
        Assert.Equal(("ReduceTerm", 1_015.97m, 277, "2049-12-28", 13_799.90m),
            (reduceTerm.GetProperty("mode").GetString(), reduceTerm.GetProperty("newMonthlyPayment").GetDecimal(),
             reduceTerm.GetProperty("newRemainingTermMonths").GetInt32(), reduceTerm.GetProperty("newLastDueDate").GetString(),
             reduceTerm.GetProperty("interestSaved").GetDecimal()));
        var reducePayment = preview.GetProperty("reducePayment");
        Assert.Equal(("ReducePayment", 966.54m, 300, 5_261.03m),
            (reducePayment.GetProperty("mode").GetString(), reducePayment.GetProperty("newMonthlyPayment").GetDecimal(),
             reducePayment.GetProperty("newRemainingTermMonths").GetInt32(), reducePayment.GetProperty("interestSaved").GetDecimal()));

        Assert.Equal(200_000m, api.Accounts.BalanceOf(account));
        Assert.Equal(300, (await api.ScheduleAsync(UserA, id)).Count);
        Assert.Equal(1, api.Sca.Calls); // only signing asked for a code
    }

    [Fact]
    public async Task Preview_Everything_IsAFullRepaymentWithoutReducePaymentProblems()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Variable");

        var full = await OkAsync(await api.PreviewEarlyRepaymentAsync(UserA, id, "200000"));
        var almost = await OkAsync(await api.PreviewEarlyRepaymentAsync(UserA, id, "199999.99"));

        Assert.True(full.GetProperty("fullRepayment").GetBoolean());
        Assert.Equal((0, 121_692.17m), (full.GetProperty("reduceTerm").GetProperty("newRemainingTermMonths").GetInt32(),
            full.GetProperty("reducePayment").GetProperty("interestSaved").GetDecimal()));
        Assert.Equal(JsonValueKind.Null, full.GetProperty("reduceTerm").GetProperty("newLastDueDate").ValueKind);
        Assert.Equal(JsonValueKind.Null, almost.GetProperty("reducePayment").ValueKind);
        Assert.Equal(1, almost.GetProperty("reduceTerm").GetProperty("newRemainingTermMonths").GetInt32());
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.234")]
    public async Task Preview_InvalidAmount_Returns400(string amount)
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA);

        var response = await api.PreviewEarlyRepaymentAsync(UserA, id, amount);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await MortgagesApi.ReadProblemAsync(response)).GetProperty("errors").TryGetProperty("amount", out _));
    }

    [Fact]
    public async Task Preview_MoreThanRemaining_Returns422()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA);

        var response = await api.PreviewEarlyRepaymentAsync(UserA, id, "200000.01");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("AMOUNT_EXCEEDS_REMAINING", await CodeAsync(response));
    }

    [Fact]
    public async Task Preview_NotSigned_Returns409()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);

        var response = await api.PreviewEarlyRepaymentAsync(UserA, id, "1000");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Repay_ReduceTermOnVariable_DebitsShortensTheScheduleAndStaysSubscribed()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA, "Variable");

        var result = await OkAsync(await api.RepayEarlyAsync(UserA, id, 10_000m, "ReduceTerm"));

        Assert.Equal(("Active", 190_000m, 1_071.87m, 275, "2026-12-28", "2049-10-28", 16_929.55m),
            (result.GetProperty("state").GetString(), result.GetProperty("remainingPrincipal").GetDecimal(),
             result.GetProperty("monthlyPayment").GetDecimal(), result.GetProperty("remainingTermMonths").GetInt32(),
             result.GetProperty("nextDueDate").GetString(), result.GetProperty("lastDueDate").GetString(),
             result.GetProperty("interestSaved").GetDecimal()));
        Assert.Equal(190_000m, api.Accounts.BalanceOf(account));
        Assert.Equal($"Mortgage {id} early repayment", api.Accounts.Ledger[^1].Description);

        var schedule = await api.ScheduleAsync(UserA, id);
        Assert.Equal(275, schedule.Count);
        Assert.Equal(190_000m, schedule.Sum(i => i.GetProperty("principalPart").GetDecimal()));
        var details = await api.DetailsAsync(UserA, id);
        Assert.Equal((true, 1_071.87m, 275), (details.GetProperty("isSubscribedToEuribor").GetBoolean(),
            details.GetProperty("monthlyPayment").GetDecimal(), details.GetProperty("remainingTermMonths").GetInt32()));
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_EARLY_REPAYMENT" && e.Details!.Contains("16929.55"));

        await api.WithDbAsync(async db =>
        {
            var record = await db.EarlyRepayments.SingleAsync(e => e.MortgageId == id);
            Assert.Equal((10_000m, 1_072.31m, 1_071.87m, 300, 275), (record.Amount, record.OldPayment, record.NewPayment, record.OldTermMonths, record.NewTermMonths));
        });
    }

    [Fact]
    public async Task Repay_ReducePaymentThenJob_CollectsTheNewInstallment()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);

        var result = await OkAsync(await api.RepayEarlyAsync(UserA, id, 10_000m, "ReducePayment"));
        api.Clock.UtcNow = FirstDue;
        await api.RunRepaymentJobAsync();

        Assert.Equal((966.54m, 300), (result.GetProperty("monthlyPayment").GetDecimal(), result.GetProperty("remainingTermMonths").GetInt32()));
        var first = (await api.ScheduleAsync(UserA, id))[0];
        Assert.Equal(("Paid", 966.54m), (first.GetProperty("status").GetString(), first.GetProperty("paidAmount").GetDecimal()));
        Assert.Equal(200_000m - 10_000m - 966.54m, api.Accounts.BalanceOf(account));
    }

    [Fact]
    public async Task Repay_Everything_ClosesRepaidAndUnsubscribes()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA, "Variable");

        var result = await OkAsync(await api.RepayEarlyAsync(UserA, id, 200_000m, "ReducePayment"));

        Assert.Equal(("Closed", "Repaid", 0m, 0, 121_692.17m),
            (result.GetProperty("state").GetString(), result.GetProperty("closureReason").GetString(),
             result.GetProperty("remainingPrincipal").GetDecimal(), result.GetProperty("remainingTermMonths").GetInt32(),
             result.GetProperty("interestSaved").GetDecimal()));
        Assert.Empty(await api.ScheduleAsync(UserA, id));
        Assert.Equal(0m, api.Accounts.BalanceOf(account));
        Assert.False((await api.DetailsAsync(UserA, id)).GetProperty("isSubscribedToEuribor").GetBoolean());
        var history = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray().Last();
        Assert.Equal(("Closed", "Repaid early (200000.00 EUR)"), (history.GetProperty("to").GetString(), history.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task Repay_MissingFields_Returns400WithEveryField()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA);

        var response = await api.RepayEarlyAsync(UserA, id, 0m, null, totpCode: " ");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await MortgagesApi.ReadProblemAsync(response)).GetProperty("errors");
        Assert.Equal(["amount", "mode", "totpCode"], errors.EnumerateObject().Select(p => p.Name).Order());
    }

    [Theory]
    [InlineData(200_000.01, "ReduceTerm", "AMOUNT_EXCEEDS_REMAINING")]
    [InlineData(199_999.99, "ReducePayment", "REMAINDER_TOO_SMALL")]
    public async Task Repay_AmountRule_Returns422WithoutAskingForTheCode(decimal amount, string mode, string code)
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);
        var codeChecksBefore = api.Sca.Calls;

        var response = await api.RepayEarlyAsync(UserA, id, amount, mode);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(code, await CodeAsync(response));
        Assert.Equal(codeChecksBefore, api.Sca.Calls);
        Assert.Equal(200_000m, api.Accounts.BalanceOf(account));
    }

    [Fact]
    public async Task Repay_WrongCode_Returns422AndChangesNothing()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);

        var response = await api.RepayEarlyAsync(UserA, id, 10_000m, "ReduceTerm", totpCode: "000000");

        Assert.Equal("SCA_FAILED", await CodeAsync(response));
        Assert.Equal(200_000m, api.Accounts.BalanceOf(account));
        Assert.Equal(300, (await api.ScheduleAsync(UserA, id)).Count);
    }

    [Fact]
    public async Task Repay_NotEnoughMoney_Returns422AndChangesNothing()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);
        api.Accounts.SetBalance(account, 9_999.99m);

        var response = await api.RepayEarlyAsync(UserA, id, 10_000m, "ReduceTerm");

        Assert.Equal("INSUFFICIENT_FUNDS", await CodeAsync(response));
        Assert.Equal(200_000m, (await api.DetailsAsync(UserA, id)).GetProperty("remainingPrincipal").GetDecimal());
    }

    [Fact]
    public async Task Repay_AccountRefusesTheDebit_Returns422WithItsCodeAndRollsBack()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);
        api.Accounts.FailNextDebitWith = "ACCOUNT_FROZEN";

        var response = await api.RepayEarlyAsync(UserA, id, 10_000m, "ReducePayment");

        Assert.Equal("ACCOUNT_FROZEN", await CodeAsync(response));
        Assert.Equal(200_000m, api.Accounts.BalanceOf(account));
        Assert.Equal((200_000m, 1_017.41m), ((await api.DetailsAsync(UserA, id)).GetProperty("remainingPrincipal").GetDecimal(),
            (await api.DetailsAsync(UserA, id)).GetProperty("monthlyPayment").GetDecimal()));
        await api.WithDbAsync(async db => Assert.False(await db.EarlyRepayments.AnyAsync()));
    }

    [Fact]
    public async Task Repay_CommitFailsAfterTheDebit_CreditsItBack()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);
        api.Commits.FailNextCommit = true;

        var response = await api.RepayEarlyAsync(UserA, id, 10_000m, "ReduceTerm");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(200_000m, api.Accounts.BalanceOf(account));
        Assert.Equal($"Reversal of mortgage {id} early repayment", api.Accounts.Ledger[^1].Description);
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_COMPENSATION");
        Assert.Equal(300, (await api.ScheduleAsync(UserA, id)).Count);
    }

    [Fact]
    public async Task Repay_InstallmentDue_Returns422InstallmentsDue()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA);
        api.Clock.UtcNow = FirstDue; // due today, the job hasn't run yet

        var response = await api.RepayEarlyAsync(UserA, id, 10_000m, "ReduceTerm");

        Assert.Equal("INSTALLMENTS_DUE", await CodeAsync(response));
    }

    [Fact]
    public async Task Repay_Delinquent_Returns409()
    {
        await using var api = await ApiAsync();
        var (id, account) = await api.ActiveMortgageAsync(UserA);
        api.Accounts.SetBalance(account, 100m);
        api.Clock.UtcNow = FirstDue;
        await api.RunRepaymentJobAsync();
        api.Accounts.SetBalance(account, 50_000m);

        var response = await api.RepayEarlyAsync(UserA, id, 10_000m, "ReduceTerm");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("INVALID_MORTGAGE_STATE", await CodeAsync(response));
        Assert.Equal(50_000m, api.Accounts.BalanceOf(account));
    }

    [Fact]
    public async Task Repay_SomeoneElsesMortgage_Returns403()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA);

        Assert.Equal(HttpStatusCode.Forbidden, (await api.RepayEarlyAsync(UserB, id, 10_000m, "ReduceTerm")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PreviewEarlyRepaymentAsync(UserB, id, "10000")).StatusCode);
    }
}
