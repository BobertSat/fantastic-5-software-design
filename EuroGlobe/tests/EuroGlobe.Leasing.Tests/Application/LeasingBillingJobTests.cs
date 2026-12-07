using EuroGlobe.Contracts.Interfaces;
using EuroGlobe.Contracts.Jobs;
using EuroGlobe.Leasing.Application;
using EuroGlobe.Leasing.Domain;
using EuroGlobe.Leasing.Persistence;
using EuroGlobe.Leasing.Tests.Postgres;
using EuroGlobe.Leasing.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Leasing.Tests.Application;

[Collection(PostgresCollection.Name)]
public sealed class LeasingBillingJobTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 12, 15);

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

    // An active contract whose first payment was taken at approval on anchor; it is next due on anchor + 1 month.
    private async Task<Guid> SeedActiveAsync(DateOnly anchor, int termMonths = 36, Guid? accountId = null, decimal fee = 428.42m)
    {
        var contract = TestContracts.New(termMonths, _user, accountId ?? _account, VehicleSeed.AudiQ4Id, fee);
        contract.Activate(anchor);
        contract.RecordPayment(anchor);
        await SaveAsync(contract);
        return contract.Id;
    }

    private Task SaveAsync(LeasingContract contract) => _harness.QueryAsync(async db =>
    {
        db.Contracts.Add(contract);
        return await db.SaveChangesAsync();
    });

    private Task<LeasingContract> LoadAsync(Guid id) =>
        _harness.QueryAsync(db => db.Contracts.AsNoTracking().SingleAsync(c => c.Id == id));

    private async Task<JobContext> RunAsync(DateOnly day, CancellationToken cancellationToken = default)
    {
        _harness.Clock.UtcNow = new DateTimeOffset(day.ToDateTime(new TimeOnly(2, 0)), TimeSpan.Zero);
        var context = new JobContext(Guid.NewGuid(), "leasing-billing", _harness.Clock.UtcNow, JobTrigger.Scheduled, _harness.Clock);
        await using var scope = _harness.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LeasingBillingJob>().ExecuteAsync(context, cancellationToken);
        return context;
    }

    private IEnumerable<RecordedDebit> DebitsFor(Guid contractId) => _harness.Accounts.Debits.Where(d => d.Reference == contractId);

    [Fact]
    public async Task DueContract_IsCharged_WithItsReference_AndMovesToNextMonth()
    {
        var id = await SeedActiveAsync(Today.AddMonths(-1));

        var context = await RunAsync(Today);

        var debit = Assert.Single(_harness.Accounts.Debits);
        Assert.Equal((_account, 428.42m, (Guid?)id), (debit.AccountId, debit.Amount, debit.Reference));
        var line = Assert.Single(debit.Lines);
        Assert.Equal((LedgerEntryType.Withdrawal, $"Leasing {id} payment 2"), (line.Type, line.Description));
        var contract = await LoadAsync(id);
        Assert.Equal((2, (DateOnly?)Today.AddMonths(1), (DateOnly?)Today, LeasingState.Active),
            (contract.PaymentsMade, contract.NextBillingDate, contract.LastPaymentOn, contract.State));
        Assert.Equal((1, 0), (context.ItemsProcessed, context.ItemsFailed));
        var audit = Assert.Single(_harness.Audit.Entries);
        Assert.Equal(("LEASING_PAYMENT", id.ToString(), "Payment 2 of 36: 428.42 EUR"), (audit.Action, audit.EntityId, audit.Details));
    }

    [Fact]
    public async Task ContractNotYetDue_IsSkipped()
    {
        var id = await SeedActiveAsync(Today.AddMonths(-1).AddDays(1));

        var context = await RunAsync(Today);

        Assert.Empty(_harness.Accounts.Debits);
        Assert.Equal(1, (await LoadAsync(id)).PaymentsMade);
        Assert.Equal(0, context.ItemsProcessed);
    }

    [Fact]
    public async Task TwoRunsOnTheSameDay_ChargeOnce()
    {
        var id = await SeedActiveAsync(Today.AddMonths(-1));

        await RunAsync(Today);
        var second = await RunAsync(Today);

        Assert.Single(_harness.Accounts.Debits);
        Assert.Equal(2, (await LoadAsync(id)).PaymentsMade);
        Assert.Equal(0, second.ItemsProcessed);
    }

    [Fact]
    public async Task LastPayment_ClosesTheContract()
    {
        var id = await SeedActiveAsync(Today.AddMonths(-1), termMonths: 2);

        await RunAsync(Today);

        var contract = await LoadAsync(id);
        Assert.Equal((LeasingState.Closed, 2, (DateOnly?)null), (contract.State, contract.PaymentsMade, contract.NextBillingDate));
        Assert.Equal(new[] { "LEASING_PAYMENT", "LEASING_CLOSED" }, _harness.Audit.Entries.Select(e => e.Action));

        await RunAsync(Today.AddMonths(1));
        Assert.Single(_harness.Accounts.Debits);
    }

    [Fact]
    public async Task AccountError_LogsTheAccountsCode_AndTheRunContinues()
    {
        var poorAccount = _harness.Accounts.AddAccount(_user, 10m);
        var poor = await SeedActiveAsync(Today.AddMonths(-1), accountId: poorAccount);
        var rich = await SeedActiveAsync(Today.AddMonths(-1));

        var context = await RunAsync(Today);

        Assert.Equal((1, 1), (context.ItemsProcessed, context.ItemsFailed));
        Assert.Single(DebitsFor(rich));
        Assert.Contains(_harness.Logs.Lines, l => l.Contains(poor.ToString(), StringComparison.Ordinal) && l.EndsWith("INSUFFICIENT_FUNDS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnexpectedError_IsStillSkippedAndReported_WithItsType()
    {
        var id = await SeedActiveAsync(Today.AddMonths(-1));
        _harness.Accounts.DebitFailure = new InvalidOperationException("A bug in the accounts module.");

        var context = await RunAsync(Today);

        Assert.Equal((0, 1), (context.ItemsProcessed, context.ItemsFailed));
        Assert.Contains(_harness.Logs.Lines, l => l.Contains(id.ToString(), StringComparison.Ordinal) && l.EndsWith("InvalidOperationException", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoMoney_IsSkippedAndReported_OthersAreCharged_AndItIsRetriedNextDay()
    {
        var poorAccount = _harness.Accounts.AddAccount(_user, 10m);
        var poor = await SeedActiveAsync(Today.AddMonths(-1), accountId: poorAccount);
        var rich = await SeedActiveAsync(Today.AddMonths(-1));

        var first = await RunAsync(Today);

        Assert.Equal((1, 1), (first.ItemsProcessed, first.ItemsFailed));
        Assert.Single(DebitsFor(rich));
        Assert.Empty(DebitsFor(poor));
        var unpaid = await LoadAsync(poor);
        Assert.Equal((1, (DateOnly?)Today), (unpaid.PaymentsMade, unpaid.NextBillingDate));

        _harness.Accounts.SetBalance(poorAccount, 1_000m);
        var retry = await RunAsync(Today.AddDays(1));

        Assert.Equal((1, 0), (retry.ItemsProcessed, retry.ItemsFailed));
        Assert.Single(DebitsFor(poor));
        var paid = await LoadAsync(poor);
        Assert.Equal((2, (DateOnly?)Today.AddMonths(1)), (paid.PaymentsMade, paid.NextBillingDate));
    }

    [Fact]
    public async Task OverdueByTwoMonths_IsChargedOncePerRun()
    {
        var id = await SeedActiveAsync(Today.AddMonths(-2));

        await RunAsync(Today);
        var afterFirst = await LoadAsync(id);
        await RunAsync(Today);
        var afterSameDay = await LoadAsync(id);
        await RunAsync(Today.AddDays(1));
        var afterNextDay = await LoadAsync(id);

        Assert.Equal((2, (DateOnly?)Today), (afterFirst.PaymentsMade, afterFirst.NextBillingDate));
        Assert.Equal(2, afterSameDay.PaymentsMade);
        Assert.Equal((3, (DateOnly?)Today.AddMonths(-2).AddMonths(3)), (afterNextDay.PaymentsMade, afterNextDay.NextBillingDate));
        Assert.Equal(2, DebitsFor(id).Count());
    }

    [Fact]
    public async Task MoreContractsThanOneBatch_AreAllCharged()
    {
        var count = LeasingBillingJob.BatchSize * 2 + 50;
        _harness.Accounts.SetBalance(_account, 1_000_000m);
        await _harness.QueryAsync(async db =>
        {
            for (var i = 0; i < count; i++)
            {
                var contract = TestContracts.New(36, _user, _account, VehicleSeed.AudiQ4Id);
                contract.Activate(Today.AddMonths(-1));
                contract.RecordPayment(Today.AddMonths(-1));
                db.Contracts.Add(contract);
            }

            return await db.SaveChangesAsync();
        });

        var context = await RunAsync(Today);

        Assert.Equal((count, 0), (context.ItemsProcessed, context.ItemsFailed));
        Assert.Equal(count, _harness.Accounts.Debits.Select(d => d.Reference).Distinct().Count());
        Assert.Equal(count, await _harness.QueryAsync(db => db.Contracts.CountAsync(c => c.PaymentsMade == 2)));
    }

    [Fact]
    public async Task FailuresAcrossBatches_DoNotStopTheRun()
    {
        var poorAccount = _harness.Accounts.AddAccount(_user, 0m);
        for (var i = 0; i < LeasingBillingJob.BatchSize + 5; i++)
        {
            await SeedActiveAsync(Today.AddMonths(-1), accountId: poorAccount);
        }

        var rich = await SeedActiveAsync(Today.AddMonths(-1));

        var context = await RunAsync(Today);

        Assert.Equal((1, LeasingBillingJob.BatchSize + 5), (context.ItemsProcessed, context.ItemsFailed));
        Assert.Single(DebitsFor(rich));
    }

    [Fact]
    public async Task Cancellation_StopsTheRun_ButTheChargeAlreadyTakenIsRecorded()
    {
        for (var i = 0; i < 3; i++)
        {
            await SeedActiveAsync(Today.AddMonths(-1));
        }

        using var cancellation = new CancellationTokenSource();
        _harness.Accounts.OnDebit = cancellation.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(Today, cancellation.Token));

        var charged = Assert.Single(_harness.Accounts.Debits);
        Assert.Equal(2, (await LoadAsync(charged.Reference!.Value)).PaymentsMade);
        Assert.Equal(1, await _harness.QueryAsync(db => db.Contracts.CountAsync(c => c.PaymentsMade == 2)));
    }

    [Fact]
    public async Task DraftRejectedAndClosedContracts_AreNeverCharged()
    {
        var draft = TestContracts.New(2, _user, _account, VehicleSeed.AudiQ4Id);
        var rejected = TestContracts.New(2, _user, _account, VehicleSeed.AudiQ4Id);
        rejected.Reject("Insurer declined: test");
        var closed = TestContracts.New(2, _user, _account, VehicleSeed.AudiQ4Id);
        closed.Activate(Today.AddMonths(-2));
        closed.RecordPayment(Today.AddMonths(-2));
        closed.RecordPayment(Today.AddMonths(-1));
        closed.Close();
        foreach (var contract in new[] { draft, rejected, closed })
        {
            await SaveAsync(contract);
        }

        var context = await RunAsync(Today.AddYears(1));

        Assert.Empty(_harness.Accounts.Debits);
        Assert.Equal(0, context.ItemsProcessed);
    }

    [Fact]
    public void Job_HasStableNameAndRunsDailyAtTwo()
    {
        using var scope = _harness.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<LeasingBillingJob>();

        Assert.Equal("leasing-billing", job.Name);
        Assert.Equal(JobScheduleKind.Daily, job.Schedule.Kind);
        Assert.Equal(new TimeOnly(2, 0), job.Schedule.TimeOfDayUtc);
    }
}
