using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Tests.Postgres;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Vaults.Tests.Application;

[Collection(PostgresCollection.Name)]
public sealed class VaultSummaryServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private VaultsHarness _harness = null!;
    private VaultScenario _vault = null!;

    public async Task InitializeAsync()
    {
        _harness = new VaultsHarness(await postgres.CreateDatabaseAsync());
        _vault = await new VaultScenario(_harness).ActiveAsync(balance: 1_850m, threshold: 3);
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private async Task<IReadOnlyList<VaultSummary>> SummariesAsync(Guid userId)
    {
        await using var scope = _harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IVaultSummaryService>().GetSummariesAsync(userId);
    }

    [Fact]
    public async Task NoVaults_ReturnsEmpty()
    {
        Assert.Empty(await SummariesAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ActiveVault_HasItsNameStatusAndBalancesFromTheAccount()
    {
        await _vault.RequestAsync(_vault.Jonas, amount: 900m);

        var summary = Assert.Single(await SummariesAsync(_vault.Laura));

        var iban = (await _harness.AsAsync(_vault.Jonas, s => s.GetAsync(_vault.VaultId))).Iban;
        Assert.Equal(
            new VaultSummary(_vault.VaultId, "Flat Vilnius Rent", "Active", 1_850m, 950m, 1, 1, _vault.AccountId, iban), summary);
    }

    [Fact]
    public async Task OnlyVaultsWhereTheUserIsAnActiveMember()
    {
        var invited = Guid.NewGuid();
        var declined = Guid.NewGuid();
        _harness.Clock.Advance(TimeSpan.FromMinutes(5));
        var forming = await _harness.AsAsync(_vault.Jonas, s => s.CreateAsync(new CreateVaultRequest("Trip fund", "EUR", [invited, declined], null)));
        await _harness.AsAsync(declined, s => s.DeclineAsync(forming.Id));

        Assert.Empty(await SummariesAsync(invited));
        Assert.Empty(await SummariesAsync(declined));
        Assert.Equal([forming.Id, _vault.VaultId], (await SummariesAsync(_vault.Jonas)).Select(s => s.VaultId));
        Assert.Equal([_vault.VaultId], (await SummariesAsync(_vault.Laura)).Select(s => s.VaultId));
    }

    [Fact]
    public async Task FormingVault_HasNoBalances()
    {
        var forming = await _harness.AsAsync(_vault.Jonas, s => s.CreateAsync(new CreateVaultRequest("Trip fund", "EUR", [], null)));

        var summary = (await SummariesAsync(_vault.Jonas)).Single(s => s.VaultId == forming.Id);

        Assert.Equal(new VaultSummary(forming.Id, "Trip fund", "Forming", null, null, 0, 0, null, null), summary);
    }

    [Fact]
    public async Task UnreadableAccount_LeavesTheBalancesEmpty_AndStillListsTheVault()
    {
        _harness.Gateway.Failing.Add("Read");

        var summary = Assert.Single(await SummariesAsync(_vault.Jonas));

        Assert.Equal((_vault.VaultId, (decimal?)null, (decimal?)null), (summary.VaultId, summary.Balance, summary.AvailableBalance));
    }

    [Fact]
    public async Task AwaitingMyVote_LeavesOutRequestsTheUserHasVotedOn_IncludingTheirOwn()
    {
        var byJonas = await _vault.RequestAsync(_vault.Jonas, amount: 100m);
        await _vault.RequestAsync(_vault.Laura, amount: 200m);
        await _vault.VoteAsync(_vault.Tomas, byJonas.Id, WithdrawalDecision.Approve);

        var counts = new Dictionary<Guid, (int, int)>();
        foreach (var member in new[] { _vault.Jonas, _vault.Laura, _vault.Tomas })
        {
            var summary = Assert.Single(await SummariesAsync(member));
            counts[member] = (summary.PendingWithdrawals, summary.AwaitingMyVote);
        }

        Assert.Equal((2, 1), counts[_vault.Jonas]);
        Assert.Equal((2, 1), counts[_vault.Laura]);
        Assert.Equal((2, 1), counts[_vault.Tomas]);
    }

    [Fact]
    public async Task ClosedAndOverdueRequests_AreNotCountedAsPending()
    {
        var rejected = await _vault.RequestAsync(_vault.Jonas, amount: 100m);
        await _vault.VoteAsync(_vault.Jonas, rejected.Id, WithdrawalDecision.Reject);
        await _vault.RequestAsync(_vault.Laura, amount: 200m);
        _harness.Clock.Advance(TimeSpan.FromHours(23));
        await _vault.RequestAsync(_vault.Tomas, amount: 300m);

        Assert.Equal((2, 2), Counts(Assert.Single(await SummariesAsync(_vault.Jonas))));

        // Laura's request is past its expiry time, but the expiry job hasn't run yet.
        _harness.Clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal((1, 1), Counts(Assert.Single(await SummariesAsync(_vault.Jonas))));
    }

    private static (int Pending, int Awaiting) Counts(VaultSummary summary) => (summary.PendingWithdrawals, summary.AwaitingMyVote);
}
