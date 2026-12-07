using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EuroGlobe.Mortgages.Domain;
using EuroGlobe.Mortgages.Tests.Api;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>Setting Euribor through the admin endpoint and its effect on mortgages (ADR-M011, M012, J006).</summary>
[Collection(PostgresCollection.Name)]
public sealed class EuriborEndpointTests(PostgresFixture postgres)
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private async Task<MortgagesDbApi> ApiAsync(params (string Key, string Value)[] settings) => new(await postgres.CreateDatabaseAsync(), settings);

    private static Task<HttpResponseMessage> SetEuriborAsync(MortgagesDbApi api, object? rate) =>
        api.CreateClient().PutAsJsonAsync("/api/admin/euribor", new { rate });

    private static async Task<JsonElement> DetailsAsync(MortgagesDbApi api, Guid user, Guid id) =>
        await api.ClientFor(user).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}");

    [Fact]
    public async Task Get_NothingSetYet_ReturnsConfiguredDefault()
    {
        await using var api = await ApiAsync();

        var overview = await api.CreateClient().GetFromJsonAsync<JsonElement>("/api/admin/euribor");

        Assert.Equal(0.0275m, overview.GetProperty("current").GetDecimal());
        Assert.True(overview.GetProperty("isDefault").GetBoolean());
        Assert.Empty(overview.GetProperty("history").EnumerateArray());
    }

    [Fact]
    public async Task Set_NewRate_IsCurrentForQuotesAndKeptInHistory()
    {
        await using var api = await ApiAsync();

        var response = await SetEuriborAsync(api, 0.0375m);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((0.0375m, 0, MortgagesDbApi.Start),
            (result.GetProperty("rate").GetDecimal(), result.GetProperty("mortgagesUpdated").GetInt32(), result.GetProperty("effectiveAt").GetDateTimeOffset()));

        var overview = await api.CreateClient().GetFromJsonAsync<JsonElement>("/api/admin/euribor");
        Assert.Equal(0.0375m, overview.GetProperty("current").GetDecimal());
        Assert.False(overview.GetProperty("isDefault").GetBoolean());
        Assert.Equal("admin", Assert.Single(overview.GetProperty("history").EnumerateArray()).GetProperty("setBy").GetString());

        var quote = await (await api.ClientFor(UserA).PostAsJsonAsync("/api/mortgages/quote", new { amount = 200_000, termMonths = 300 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1_186.73m, quote.GetProperty("options")[1].GetProperty("monthlyPayment").GetDecimal()); // 3.75 % + 1.40 %
        Assert.Contains(api.Audit.Entries, e => e.Action == "EURIBOR_SET" && e.UserId is null);
    }

    [Fact]
    public async Task Set_SubscribedVariableMortgage_GetsNewInstallmentAndScheduleAndRateChange()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Variable");

        var result = await (await SetEuriborAsync(api, 0.0375m)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, result.GetProperty("mortgagesUpdated").GetInt32());
        var details = await DetailsAsync(api, UserA, id);
        Assert.Equal((0.0515m, 1_186.73m), (details.GetProperty("annualRate").GetDecimal(), details.GetProperty("monthlyPayment").GetDecimal()));
        var schedule = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/schedule")).EnumerateArray().ToList();
        Assert.Equal(1_186.73m, schedule[0].GetProperty("amount").GetDecimal());
        Assert.Equal(200_000m, schedule.Sum(r => r.GetProperty("principalPart").GetDecimal()));

        await api.WithDbAsync(async db =>
        {
            var change = await db.RateChanges.SingleAsync(c => c.MortgageId == id);
            Assert.Equal((0.0275m, 0.0375m, 1_072.31m, 1_186.73m), (change.OldEuribor, change.NewEuribor, change.OldPayment, change.NewPayment));
        });
        Assert.Contains(api.Audit.Entries, e => e.Action == "MORTGAGE_RATE_CHANGED" && e.EntityId == id.ToString() && e.UserId == UserA);
    }

    [Fact]
    public async Task Set_FixedAndUnsignedMortgages_AreNotTouched()
    {
        await using var api = await ApiAsync();
        var (fixedId, _) = await api.ActiveMortgageAsync(UserA, "Fixed");
        var (approvedId, _) = await api.ApprovedMortgageAsync(UserB);
        await api.DecideRateAsync(UserB, approvedId, "Variable");

        var result = await (await SetEuriborAsync(api, 0.0375m)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(0, result.GetProperty("mortgagesUpdated").GetInt32());
        Assert.Equal(1_017.41m, (await DetailsAsync(api, UserA, fixedId)).GetProperty("monthlyPayment").GetDecimal());
        Assert.Equal(1_072.31m, (await DetailsAsync(api, UserB, approvedId)).GetProperty("monthlyPayment").GetDecimal());
    }

    [Fact]
    public async Task Sign_AfterEuriborChanged_UsesTodaysEuribor()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ApprovedMortgageAsync(UserA);
        await api.DecideRateAsync(UserA, id, "Variable");
        await SetEuriborAsync(api, 0.0375m);

        var signed = await (await api.SignAsync(UserA, id)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal((0.0515m, 1_186.73m), (signed.GetProperty("annualRate").GetDecimal(), signed.GetProperty("monthlyPayment").GetDecimal()));
        Assert.True(signed.GetProperty("isSubscribedToEuribor").GetBoolean());
    }

    [Fact]
    public async Task Set_PaidAndOverdueInstallments_KeepTheirAmounts()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Variable");
        await api.WithDbAsync(async db =>
        {
            var rows = await db.Installments.Where(i => i.MortgageId == id && i.Seq <= 2).ToListAsync();
            rows.Single(i => i.Seq == 1).Status = InstallmentStatus.Paid;
            rows.Single(i => i.Seq == 2).Status = InstallmentStatus.Overdue;
        });

        await SetEuriborAsync(api, 0.0375m);

        var schedule = (await api.ClientFor(UserA).GetFromJsonAsync<JsonElement>($"/api/mortgages/{id}/schedule")).EnumerateArray().ToList();
        Assert.Equal([1_072.31m, 1_072.31m, 1_186.10m], schedule.Take(3).Select(r => r.GetProperty("amount").GetDecimal()));
        Assert.Equal(200_000m, schedule.Sum(r => r.GetProperty("principalPart").GetDecimal()));
    }

    [Fact]
    public async Task Set_ClosedMortgage_IsNotNotified()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Variable");
        await api.WithDbAsync(async db => (await db.Mortgages.SingleAsync(m => m.Id == id)).CloseRepaid(new StateChange(MortgagesDbApi.Start, "test")));

        var result = await (await SetEuriborAsync(api, 0.0375m)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(0, result.GetProperty("mortgagesUpdated").GetInt32());
    }

    [Fact]
    public async Task Set_DelinquentMortgage_IsUpdated()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Variable");
        await api.WithDbAsync(async db =>
            (await db.Mortgages.SingleAsync(m => m.Id == id)).MarkOverdue(new DateOnly(2026, 12, 28), new StateChange(MortgagesDbApi.Start, "test")));

        var result = await (await SetEuriborAsync(api, 0.0375m)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, result.GetProperty("mortgagesUpdated").GetInt32());
    }

    [Fact]
    public async Task Set_Zero_StillWorks()
    {
        await using var api = await ApiAsync();
        var (id, _) = await api.ActiveMortgageAsync(UserA, "Variable");

        Assert.Equal(HttpStatusCode.OK, (await SetEuriborAsync(api, 0m)).StatusCode);

        Assert.Equal(790.51m, (await DetailsAsync(api, UserA, id)).GetProperty("monthlyPayment").GetDecimal()); // 0 % + 1.40 %
    }

    [Fact]
    public async Task Set_SameRateTwice_SecondChangesNoMortgage()
    {
        await using var api = await ApiAsync();
        await api.ActiveMortgageAsync(UserA, "Variable");
        await SetEuriborAsync(api, 0.0375m);

        var second = await (await SetEuriborAsync(api, 0.0375m)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(0, second.GetProperty("mortgagesUpdated").GetInt32());
    }

    [Theory]
    [InlineData(-0.001)]
    [InlineData(0.2001)]
    [InlineData(0.0375001)]
    [InlineData(null)]
    public async Task Set_InvalidRate_Returns400(double? rate)
    {
        await using var api = await ApiAsync();

        var response = await SetEuriborAsync(api, rate is null ? null : (decimal)rate.Value);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await MortgagesApi.ReadProblemAsync(response)).GetProperty("errors").TryGetProperty("rate", out _));
    }

    [Fact]
    public async Task AdminEndpointsDisabled_EuriborEndpointDoesNotExist()
    {
        await using var api = await ApiAsync(("Demo:EnableAdminEndpoints", "false"));

        Assert.Equal(HttpStatusCode.NotFound, (await api.CreateClient().GetAsync("/api/admin/euribor")).StatusCode);
    }
}
