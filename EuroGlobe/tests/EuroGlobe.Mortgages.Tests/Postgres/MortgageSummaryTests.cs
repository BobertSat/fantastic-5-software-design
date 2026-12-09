using EuroGlobe.Contracts.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Mortgages.Tests.Postgres;

/// <summary>The SCR-05 mortgage card contract for member 5's dashboard (ADR-M022), resolved from the real API host.</summary>
[Collection(PostgresCollection.Name)]
public sealed class MortgageSummaryTests(PostgresFixture postgres)
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset FirstDue = new(2026, 12, 28, 3, 0, 0, TimeSpan.Zero);

    private async Task<MortgagesDbApi> ApiAsync() => new(await postgres.CreateDatabaseAsync(), ("Database:MigrateOnStartup", "true"));

    private static async Task<IReadOnlyList<MortgageSummary>> SummariesAsync(MortgagesDbApi api, Guid userId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMortgageSummaryService>().GetSummariesAsync(userId);
    }

    [Fact]
    public async Task GetSummaries_EveryKindOfMortgage_OpenOnesInPriorityOrder()
    {
        await using var api = await ApiAsync();
        var (approved, _) = await api.ApprovedMortgageAsync(UserA);
        var (variable, _) = await api.ActiveMortgageAsync(UserA, "Variable");
        var (delinquent, poorAccount) = await api.ActiveMortgageAsync(UserA);
        api.Accounts.SetBalance(poorAccount, 100m);
        var (repaid, _) = await api.ActiveMortgageAsync(UserA);
        (await api.RepayEarlyAsync(UserA, repaid, 200_000m, "ReduceTerm")).EnsureSuccessStatusCode();
        var rejected = MortgagesDbApi.ValidApplication(api.Accounts.AddAccount(UserA));
        rejected["netMonthlyIncome"] = 1_000m;
        (await api.ApplyAsync(UserA, rejected)).EnsureSuccessStatusCode();
        await api.ActiveMortgageAsync(UserB);
        api.Clock.UtcNow = FirstDue;
        await api.RunRepaymentJobAsync(); // pays the variable one's installment 1; the fixed one goes Delinquent

        var summaries = await SummariesAsync(api, UserA);

        Assert.Equal([delinquent, variable, approved], summaries.Select(s => s.MortgageId));
        Assert.Equal(
            new MortgageSummary(delinquent, "Delinquent", "Fixed", 0.0365m, 200_000m, 200_000m, 1_017.41m, 300, new DateOnly(2026, 12, 28), 1_017.41m, 1_017.41m),
            summaries[0]);
        Assert.Equal(
            new MortgageSummary(variable, "Active", "Variable", 0.0415m, 200_000m, 199_619.36m, 1_072.31m, 299, new DateOnly(2027, 1, 28), 1_072.31m, 0m),
            summaries[1]);
        Assert.Equal(
            new MortgageSummary(approved, "Approved", null, null, 200_000m, 200_000m, null, 300, null, null, 0m),
            summaries[2]);
    }

    [Fact]
    public async Task GetSummaries_NoMortgages_IsEmpty()
    {
        await using var api = await ApiAsync();
        await api.ActiveMortgageAsync(UserB);

        Assert.Empty(await SummariesAsync(api, UserA));
    }
}
