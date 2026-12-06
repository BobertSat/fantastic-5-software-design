using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Mortgages.Tests.Api;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>
/// The daily repayment job, paying what is due, delinquency, termination and full repayment (ADR-M009, ADR-M010).
/// Signed at <see cref="MortgagesDbApi.Start"/> (30 Nov 2026), so installment 1 is due on 28 Dec 2026.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class RepaymentTests(PostgresFixture postgres)
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset FirstDue = new(2026, 12, 28, 3, 0, 0, TimeSpan.Zero);

    // The jobs schema is needed for the job's run history, so every module is migrated on startup.
    private async Task<MortgagesDbApi> ApiAsync() => new(await postgres.CreateDatabaseAsync(), ("Database:MigrateOnStartup", "true"));

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await MortgagesApi.ReadProblemAsync(response)).GetProperty("code").GetString();

    /// <summary>An Active fixed mortgage (installment 1,017.41) whose account holds <paramref name="balance"/>.</summary>
    private static async Task<(Guid Id, Guid Account)> ActiveAsync(MortgagesDbApi api, decimal balance, string rateType = "Fixed")
    {
        var (id, account) = await api.ActiveMortgageAsync(UserA, rateType);
        api.Accounts.SetBalance(account, balance);
        return (id, account);
    }

    private static async Task<(Guid Id, Guid Account)> DelinquentAsync(MortgagesDbApi api)
    {
        var mortgage = await ActiveAsync(api, 100m);
        api.Clock.UtcNow = FirstDue;
        await api.RunRepaymentJobAsync();
        return mortgage;
    }

    [Fact]
    public async Task Job_OnDueDateWithMoney_PaysTheInstallment()
    {
        await using var api = await ApiAsync();
        var (id, account) = await ActiveAsync(api, 5_000m);
        api.Clock.UtcNow = FirstDue;

        var run = await api.RunRepaymentJobAsync();

        Assert.Equal(("Succeeded", 1, 0), (run.GetProperty("status").GetString(), run.GetProperty("itemsProcessed").GetInt32(), run.GetProperty("itemsFailed").GetInt32()));
        var first = (await api.ScheduleAsync(UserA, id))[0];
        Assert.Equal(("Paid", 1_017.41m, FirstDue), (first.GetProperty("status").GetString(), first.GetProperty("paidAmount").GetDecimal(), first.GetProperty("paidAt").GetDateTimeOffset()));
        var details = await api.DetailsAsync(UserA, id);
        Assert.Equal(("Active", 199_590.92m, 299, "2027-01-28"),
            (details.GetProperty("state").GetString(), details.GetProperty("remainingPrincipal").GetDecimal(),
             details.GetProperty("remainingTermMonths").GetInt32(), details.GetProperty("nextDueDate").GetString()));
        Assert.Equal(5_000m - 1_017.41m, api.Accounts.BalanceOf(account));
        Assert.Contains("installment 1 due 2026-12-28", api.Accounts.Ledger[^1].Description);
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_INSTALLMENTS_PAID");
    }

    [Fact]
    public async Task Job_BeforeDueDate_DoesNothing()
    {
        await using var api = await ApiAsync();
        var (id, account) = await ActiveAsync(api, 5_000m);
        api.Clock.UtcNow = FirstDue.AddDays(-1);

        var run = await api.RunRepaymentJobAsync();

        Assert.Equal(0, run.GetProperty("itemsProcessed").GetInt32());
        Assert.Equal(5_000m, api.Accounts.BalanceOf(account));
        Assert.Equal("Scheduled", (await api.ScheduleAsync(UserA, id))[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Job_TwiceOnTheSameDay_SecondRunChangesNothing()
    {
        await using var api = await ApiAsync();
        var (_, account) = await ActiveAsync(api, 5_000m);
        api.Clock.UtcNow = FirstDue;

        await api.RunRepaymentJobAsync();
        var second = await api.RunRepaymentJobAsync();

        Assert.Equal(0, second.GetProperty("itemsProcessed").GetInt32());
        Assert.Equal(5_000m - 1_017.41m, api.Accounts.BalanceOf(account));
    }

    [Fact]
    public async Task Job_NotEnoughMoney_MakesItDelinquentOnTheDueDate()
    {
        await using var api = await ApiAsync();
        var (id, account) = await DelinquentAsync(api);

        Assert.Equal("Overdue", (await api.ScheduleAsync(UserA, id))[0].GetProperty("status").GetString());
        var details = await api.DetailsAsync(UserA, id);
        Assert.Equal(("Delinquent", "2026-12-28"), (details.GetProperty("state").GetString(), details.GetProperty("delinquentSince").GetString()));
        Assert.Equal(100m, api.Accounts.BalanceOf(account));
        var last = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray().Last();
        Assert.Equal(("Active", "Delinquent", "system"), (last.GetProperty("from").GetString(), last.GetProperty("to").GetString(), last.GetProperty("actor").GetString()));
        Assert.StartsWith("Installment 1 due 2026-12-28", last.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Job_MoneyForOnlyTheOldest_PaysItAndTheRestIsOverdue()
    {
        await using var api = await ApiAsync();
        var (id, _) = await ActiveAsync(api, 1_500m);
        api.Clock.UtcNow = FirstDue.AddMonths(1); // installments 1 and 2 are both due

        var run = await api.RunRepaymentJobAsync();

        Assert.Equal(1, run.GetProperty("itemsProcessed").GetInt32());
        var rows = await api.ScheduleAsync(UserA, id);
        Assert.Equal(["Paid", "Overdue", "Scheduled"], rows.Take(3).Select(r => r.GetProperty("status").GetString()));
        var details = await api.DetailsAsync(UserA, id);
        Assert.Equal(("Delinquent", "2027-01-28"), (details.GetProperty("state").GetString(), details.GetProperty("delinquentSince").GetString()));
    }

    [Fact]
    public async Task Job_MoneyArrivesLater_CollectsTheOverdueInstallmentAndRegularizes()
    {
        await using var api = await ApiAsync();
        var (id, account) = await DelinquentAsync(api);
        api.Accounts.SetBalance(account, 5_000m);
        api.Clock.UtcNow = FirstDue.AddDays(1);

        await api.RunRepaymentJobAsync();

        var details = await api.DetailsAsync(UserA, id);
        Assert.Equal("Active", details.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("delinquentSince").ValueKind);
        Assert.Equal("Paid", (await api.ScheduleAsync(UserA, id))[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Job_AccountRefusesTheDebit_TreatedAsMissed()
    {
        await using var api = await ApiAsync();
        var (id, account) = await ActiveAsync(api, 5_000m);
        api.Accounts.FailNextDebitWith = "ACCOUNT_NOT_ACTIVE";
        api.Clock.UtcNow = FirstDue;

        var run = await api.RunRepaymentJobAsync();

        Assert.Equal("Succeeded", run.GetProperty("status").GetString());
        Assert.Equal("Delinquent", (await api.DetailsAsync(UserA, id)).GetProperty("state").GetString());
        Assert.Equal(5_000m, api.Accounts.BalanceOf(account));
    }

    [Fact]
    public async Task Job_CommitFailsAfterDebit_ReversesTheMoneyAndCountsTheFailure()
    {
        await using var api = await ApiAsync();
        var (id, account) = await ActiveAsync(api, 5_000m);
        api.Commits.FailNextCommit = true;
        api.Clock.UtcNow = FirstDue;

        var run = await api.RunRepaymentJobAsync();

        Assert.Equal(1, run.GetProperty("itemsFailed").GetInt32());
        Assert.Equal(5_000m, api.Accounts.BalanceOf(account));
        Assert.Equal([-1_017.41m, 1_017.41m], api.Accounts.Ledger.TakeLast(2).Select(l => l.Amount));
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_COMPENSATION");
        Assert.Equal("Scheduled", (await api.ScheduleAsync(UserA, id))[0].GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(90, "Delinquent", null)]           // 28 Dec + 90 days = 28 Mar: not yet
    [InlineData(91, "Closed", "Terminated")]       // more than 90 days delinquent
    public async Task Job_LongDelinquency_TerminatesAfter90Days(int daysLater, string state, string? reason)
    {
        await using var api = await ApiAsync();
        var (id, _) = await DelinquentAsync(api);
        api.Clock.UtcNow = FirstDue.AddDays(daysLater);

        await api.RunRepaymentJobAsync();

        var details = await api.DetailsAsync(UserA, id);
        Assert.Equal(state, details.GetProperty("state").GetString());
        Assert.Equal(reason, details.GetProperty("closureReason").ValueKind == JsonValueKind.Null ? null : details.GetProperty("closureReason").GetString());
    }

    [Fact]
    public async Task Job_FinalInstallment_ClosesAsRepaidAndUnsubscribes()
    {
        await using var api = await ApiAsync();
        var (id, _) = await ActiveAsync(api, 5_000m, "Variable");
        await api.WithDbAsync(async db =>
        {
            var mortgage = await db.Mortgages.Include(m => m.Installments).SingleAsync(m => m.Id == id);
            mortgage.RecordPaid(mortgage.Installments.Where(i => i.Seq < 300).ToList(), MortgagesDbApi.Start);
        });
        api.Clock.UtcNow = new DateTimeOffset(2051, 11, 28, 3, 0, 0, TimeSpan.Zero); // installment 300

        await api.RunRepaymentJobAsync();

        var details = await api.DetailsAsync(UserA, id);
        Assert.Equal(("Closed", "Repaid", 0m), (details.GetProperty("state").GetString(), details.GetProperty("closureReason").GetString(), details.GetProperty("remainingPrincipal").GetDecimal()));
        Assert.False(details.GetProperty("isSubscribedToEuribor").GetBoolean());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("nextDueDate").ValueKind);
    }

    // --- Paying what is due (no TOTP) ---

    [Fact]
    public async Task PayDue_Delinquent_PaysAndReturnsToActive()
    {
        await using var api = await ApiAsync();
        var (id, account) = await DelinquentAsync(api);
        api.Accounts.SetBalance(account, 5_000m);
        var codeChecksBefore = api.Sca.Calls; // signing used one

        var response = await api.PayDueAsync(UserA, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((1, 1_017.41m, "Active", "2027-01-28"),
            (result.GetProperty("installmentsPaid").GetInt32(), result.GetProperty("amountPaid").GetDecimal(),
             result.GetProperty("state").GetString(), result.GetProperty("nextDueDate").GetString()));
        Assert.Equal(5_000m - 1_017.41m, api.Accounts.BalanceOf(account));
        var last = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray().Last();
        Assert.Equal(("Delinquent", "Active", $"user:{UserA}"), (last.GetProperty("from").GetString(), last.GetProperty("to").GetString(), last.GetProperty("actor").GetString()));
        Assert.Equal(codeChecksBefore, api.Sca.Calls); // no TOTP for paying what is due (ADR-M013)
    }

    [Fact]
    public async Task PayDue_NotEnoughMoney_Returns422AndChangesNothing()
    {
        await using var api = await ApiAsync();
        var (id, _) = await DelinquentAsync(api);

        var response = await api.PayDueAsync(UserA, id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("INSUFFICIENT_FUNDS", await CodeAsync(response));
        Assert.Equal("Delinquent", (await api.DetailsAsync(UserA, id)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task PayDue_NothingDue_Returns422()
    {
        await using var api = await ApiAsync();
        var (id, _) = await ActiveAsync(api, 5_000m);

        var response = await api.PayDueAsync(UserA, id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("NOTHING_DUE", await CodeAsync(response));
    }

    [Fact]
    public async Task PayDue_DebitRefused_Returns422WithAccountCode()
    {
        await using var api = await ApiAsync();
        var (id, account) = await DelinquentAsync(api);
        api.Accounts.SetBalance(account, 5_000m);
        api.Accounts.FailNextDebitWith = "ACCOUNT_NOT_ACTIVE";

        var response = await api.PayDueAsync(UserA, id);

        Assert.Equal("ACCOUNT_NOT_ACTIVE", await CodeAsync(response));
        Assert.Equal("Delinquent", (await api.DetailsAsync(UserA, id)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task PayDue_NotYetSignedOrSomeoneElses_Returns409Or403()
    {
        await using var api = await ApiAsync();
        var (approved, _) = await api.ApprovedMortgageAsync(UserA);
        var (active, _) = await ActiveAsync(api, 5_000m);

        Assert.Equal(HttpStatusCode.Conflict, (await api.PayDueAsync(UserA, approved)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PayDueAsync(UserB, active)).StatusCode);
    }

    // --- Admin termination ---

    [Fact]
    public async Task AdminTerminate_Delinquent_ClosesAsTerminatedByAdmin()
    {
        await using var api = await ApiAsync();
        var (id, _) = await DelinquentAsync(api);

        var response = await api.CreateClient().PostAsync($"/api/admin/mortgages/{id}/terminate", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Closed", "Terminated"), (body.GetProperty("state").GetString(), body.GetProperty("closureReason").GetString()));
        var last = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/history")).EnumerateArray().Last();
        Assert.Equal("admin", last.GetProperty("actor").GetString());
    }

    [Fact]
    public async Task AdminTerminate_ActiveOrUnknown_Returns409Or404()
    {
        await using var api = await ApiAsync();
        var (active, _) = await ActiveAsync(api, 5_000m);

        Assert.Equal(HttpStatusCode.Conflict, (await api.CreateClient().PostAsync($"/api/admin/mortgages/{active}/terminate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.CreateClient().PostAsync($"/api/admin/mortgages/{Guid.NewGuid()}/terminate", null)).StatusCode);
    }

    // --- The Phase 9 demo, only through admin endpoints and the real simulated clock ---

    [Fact]
    public async Task Demo_AdvanceClockRunJobPayOverdue_WorksThroughTheAdminEndpoints()
    {
        await using var api = new MortgagesDbApi(await postgres.CreateDatabaseAsync(),
            ("Database:MigrateOnStartup", "true"), ("Jobs:UseSimulatedClock", "true")) { UseFakeClock = false };
        var (id, account) = await api.ActiveMortgageAsync(UserA);
        api.Accounts.SetBalance(account, 0m);
        var admin = api.CreateClient();

        (await admin.PostAsJsonAsync("/api/admin/clock/advance", new { days = 32 })).EnsureSuccessStatusCode();
        await api.RunRepaymentJobAsync();
        Assert.Equal("Delinquent", (await api.DetailsAsync(UserA, id)).GetProperty("state").GetString());

        api.Accounts.SetBalance(account, 5_000m);
        (await api.PayDueAsync(UserA, id)).EnsureSuccessStatusCode();

        Assert.Equal("Active", (await api.DetailsAsync(UserA, id)).GetProperty("state").GetString());
    }
}
