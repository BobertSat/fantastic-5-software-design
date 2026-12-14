using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Domain.Insurance;
using EuroGlobe.Leasing.Persistence;
using EuroGlobe.Leasing.Tests.Postgres;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Leasing.Tests.Application;

[Collection(PostgresCollection.Name)]
public sealed class LeasingSummaryServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private LeasingHarness _harness = null!;
    private Guid _user;
    private Guid _account;

    public async Task InitializeAsync()
    {
        _harness = new LeasingHarness(await postgres.CreateDatabaseAsync());
        _user = _harness.CurrentUser.UserId!.Value;
        _account = _harness.Accounts.AddAccount(_user, 100_000m);
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private async Task<IReadOnlyList<LeasingSummary>> SummariesAsync(Guid userId)
    {
        await using var scope = _harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILeasingSummaryService>().GetSummariesAsync(userId);
    }

    private Task<LeasingContractView> QuoteAsync(Guid vehicleId, Guid? accountId = null) =>
        _harness.RunAsync(s => s.CreateQuoteAsync(
            new LeasingQuoteRequest(vehicleId, accountId ?? _account, 36, 20_000, 5_000m, BaseInsuranceType.FullKasko, false, false)));

    private Task<ApprovalResultView> ApproveAsync(Guid id) => _harness.RunAsync(s => s.ApproveAsync(id, FakeScaService.ValidCode));

    [Fact]
    public async Task NoContracts_ReturnsEmpty()
    {
        Assert.Empty(await SummariesAsync(_user));
    }

    [Fact]
    public async Task ActiveContract_HasTheVehicleModelFeeAndNextBillingDate()
    {
        var quote = await QuoteAsync(VehicleSeed.AudiQ4Id);
        var approved = await ApproveAsync(quote.Id);

        var summary = Assert.Single(await SummariesAsync(_user));

        Assert.Equal(
            new LeasingSummary(quote.Id, "Audi Q4 45 e-tron", "Active", quote.MonthlyFee, approved.NextBillingDate),
            summary);
        Assert.NotNull(summary.NextBillingDate);
    }

    [Fact]
    public async Task OnlyActiveContracts_DraftRejectedAndClosedAreLeftOut()
    {
        var active = await QuoteAsync(VehicleSeed.AudiQ4Id);
        await ApproveAsync(active.Id);
        await QuoteAsync(VehicleSeed.TeslaModel3Id);
        var rejected = await QuoteAsync(VehicleSeed.PorscheTaycanId);
        Assert.Equal(LeasingState.Rejected, (await ApproveAsync(rejected.Id)).Status);
        var closed = await QuoteAsync(VehicleSeed.TeslaModel3Id);
        await ApproveAsync(closed.Id);
        await _harness.QueryAsync(db => db.Contracts.Where(c => c.Id == closed.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.State, LeasingState.Closed)));

        var summaries = await SummariesAsync(_user);

        Assert.Equal([active.Id], summaries.Select(s => s.ContractId));
    }

    [Fact]
    public async Task AnotherUsersContracts_AreLeftOut()
    {
        var mine = await QuoteAsync(VehicleSeed.AudiQ4Id);
        await ApproveAsync(mine.Id);
        var other = Guid.NewGuid();
        _harness.CurrentUser.UserId = other;
        _harness.Kyc.Verify(other);
        var theirs = await QuoteAsync(VehicleSeed.TeslaModel3Id, _harness.Accounts.AddAccount(other, 100_000m));
        await ApproveAsync(theirs.Id);

        Assert.Equal([mine.Id], (await SummariesAsync(_user)).Select(s => s.ContractId));
        Assert.Equal([theirs.Id], (await SummariesAsync(other)).Select(s => s.ContractId));
    }

    [Fact]
    public async Task SortedByNextBillingDate_NotByWhenQuoted()
    {
        var quotedFirst = await QuoteAsync(VehicleSeed.AudiQ4Id);
        var quotedSecond = await QuoteAsync(VehicleSeed.TeslaModel3Id);
        await ApproveAsync(quotedSecond.Id);
        _harness.Clock.UtcNow = LeasingHarness.Now.AddDays(5);
        await ApproveAsync(quotedFirst.Id);

        var summaries = await SummariesAsync(_user);

        Assert.Equal([quotedSecond.Id, quotedFirst.Id], summaries.Select(s => s.ContractId));
        Assert.True(summaries[0].NextBillingDate < summaries[1].NextBillingDate);
    }
}
