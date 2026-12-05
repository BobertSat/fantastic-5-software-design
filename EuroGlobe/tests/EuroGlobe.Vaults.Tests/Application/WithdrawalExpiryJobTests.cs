using EuroGlobe.Contracts.Jobs;
using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Application.Withdrawals;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Tests.Postgres;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EuroGlobe.Vaults.Tests.Application;

[Collection(PostgresCollection.Name)]
public sealed class WithdrawalExpiryJobTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset Expiry = VaultsHarness.Now.AddHours(24);

    private VaultsHarness _harness = null!;
    private VaultScenario _vault = null!;

    public async Task InitializeAsync()
    {
        _harness = new VaultsHarness(await postgres.CreateDatabaseAsync());
        _vault = await new VaultScenario(_harness).ActiveAsync();
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private async Task<JobContext> RunAsync(DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        var clock = new FakeClock(at);
        var context = new JobContext(Guid.NewGuid(), "vault-withdrawal-expiry", at, JobTrigger.Scheduled, clock);
        await using var scope = _harness.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WithdrawalExpiryJob>().ExecuteAsync(context, cancellationToken);
        return context;
    }

    private static async Task<object?> CaptureAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [Fact]
    public async Task Expired_IsExpiredAndReleased_AuditedAndNotified()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        var context = await RunAsync(Expiry.AddMinutes(3));

        Assert.Equal((1, 0), (context.ItemsProcessed, context.ItemsFailed));
        var stored = await _vault.LoadAsync(created.Id);
        Assert.Equal((WithdrawalStatus.Expired, (DateTimeOffset?)Expiry.AddMinutes(3)), (stored.Status, stored.DecidedAt));
        Assert.Equal(1_850m, await _vault.AvailableAsync());
        var audit = _harness.Audit.Entries[^1];
        Assert.Equal(("VAULT_WITHDRAWAL_EXPIRED", (Guid?)null, created.Id.ToString()), (audit.Action, audit.UserId, audit.EntityId));
        var notice = _harness.Notifier.Sent[^1];
        Assert.Equal((VaultNotificationKind.WithdrawalExpired, 3), (notice.Kind, notice.Recipients.Count));
    }

    [Fact]
    public async Task NotYetExpired_IsUntouched()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        var context = await RunAsync(Expiry.AddTicks(-1));

        Assert.Equal(0, context.ItemsProcessed);
        Assert.Equal(WithdrawalStatus.Pending, (await _vault.LoadAsync(created.Id)).Status);
        Assert.Equal(950m, await _vault.AvailableAsync());
    }

    [Fact]
    public async Task ExactlyAtExpiresAt_Expires()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        await RunAsync(Expiry);

        Assert.Equal(WithdrawalStatus.Expired, (await _vault.LoadAsync(created.Id)).Status);
    }

    [Fact]
    public async Task TwoRuns_ReleaseOnce()
    {
        await _vault.RequestAsync(_vault.Jonas, 300m);
        await _vault.RequestAsync(_vault.Jonas, 400m);
        await _vault.RequestAsync(_vault.Jonas, 500m);
        _harness.Clock.UtcNow = Expiry.AddHours(1);
        var later = await _vault.RequestAsync(_vault.Jonas, 100m);

        var first = await RunAsync(Expiry.AddMinutes(5));
        var second = await RunAsync(Expiry.AddMinutes(10));

        Assert.Equal((3, 0), (first.ItemsProcessed, second.ItemsProcessed));
        Assert.Equal(1_750m, await _vault.AvailableAsync());
        Assert.Equal(WithdrawalStatus.Pending, (await _vault.LoadAsync(later.Id)).Status);
    }

    [Fact]
    public async Task ApproveWhileTheJobWaits_TheVoteWins_PaidOnceAndNotExpired()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);
        _harness.Clock.UtcNow = Expiry.AddMinutes(-1);
        // The vote holds the row lock while it pays out.
        _harness.Gateway.TransferDelay = TimeSpan.FromMilliseconds(500);

        var vote = Task.Run(() => _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Approve));
        await Task.Delay(150);
        var job = await RunAsync(Expiry.AddMinutes(1));
        var result = await vote;

        Assert.Equal(WithdrawalStatus.Executed, result.Status);
        Assert.Equal(0, job.ItemsProcessed);
        Assert.Equal(WithdrawalStatus.Executed, (await _vault.LoadAsync(created.Id)).Status);
        Assert.Single(_harness.Gateway.Inner.Payouts);
        Assert.Equal((950m, 950m), (await _vault.BalanceAsync(), await _vault.AvailableAsync()));
    }

    [Fact]
    public async Task ApproveWhileTheJobHoldsTheLock_TheJobWins_ExpiredAndNotPaid()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);
        _harness.Clock.UtcNow = Expiry.AddMinutes(1);
        // The job holds the row lock while it releases the money.
        _harness.Gateway.ReleaseDelay = TimeSpan.FromMilliseconds(500);

        var job = Task.Run(() => RunAsync(Expiry.AddMinutes(1)));
        // Wait until the job is releasing (it holds the lock now); a fixed delay was too short on a busy machine.
        await _harness.Gateway.ReleaseStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var vote = await CaptureAsync(() => _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Approve));
        var context = await job;

        Assert.Equal(1, context.ItemsProcessed);
        Assert.Equal(VaultErrorCodes.InvalidWithdrawalState, Assert.IsType<VaultConflictException>(vote).Code);
        Assert.Equal(WithdrawalStatus.Expired, (await _vault.LoadAsync(created.Id)).Status);
        Assert.Empty(_harness.Gateway.Inner.Payouts);
        Assert.Equal(1_850m, await _vault.AvailableAsync());
    }

    [Fact]
    public async Task ReleaseFails_IsReported_OthersContinue_AndItIsRetriedNextRun()
    {
        var failing = await _vault.RequestAsync(_vault.Jonas, 300m);
        var fine = await _vault.RequestAsync(_vault.Jonas, 400m);
        _harness.Gateway.FailReleaseOf = 300m;

        var first = await RunAsync(Expiry.AddMinutes(5));

        Assert.Equal((1, 1), (first.ItemsProcessed, first.ItemsFailed));
        Assert.Equal(WithdrawalStatus.Pending, (await _vault.LoadAsync(failing.Id)).Status);
        Assert.Equal(WithdrawalStatus.Expired, (await _vault.LoadAsync(fine.Id)).Status);
        Assert.Equal(1_550m, await _vault.AvailableAsync());

        _harness.Gateway.FailReleaseOf = null;
        var retry = await RunAsync(Expiry.AddMinutes(10));

        Assert.Equal((1, 0), (retry.ItemsProcessed, retry.ItemsFailed));
        Assert.Equal(WithdrawalStatus.Expired, (await _vault.LoadAsync(failing.Id)).Status);
        Assert.Equal(1_850m, await _vault.AvailableAsync());
    }

    [Fact]
    public async Task MoreThanOneBatch_AreAllExpired()
    {
        var count = WithdrawalExpiryJob.BatchSize * 2 + 5;
        await _harness.QueryAsync(db =>
        {
            for (var i = 0; i < count; i++)
            {
                db.Withdrawals.Add(WithdrawalRequest.Create(_vault.VaultId, _vault.Jonas, 1m, VaultScenario.ToIban, "x", VaultsHarness.Now, TimeSpan.FromHours(24)));
            }

            return db.SaveChangesAsync();
        });
        await _harness.Gateway.Inner.ReserveAsync(_vault.AccountId, count);

        var context = await RunAsync(Expiry);

        Assert.Equal(count, context.ItemsProcessed);
        Assert.Equal(1_850m, await _vault.AvailableAsync());
        Assert.Equal(0, await _harness.QueryAsync(db => db.Withdrawals.CountAsync(w => w.Status == WithdrawalStatus.Pending)));
    }

    [Fact]
    public async Task Cancellation_StopsBetweenItems_TheOneDoneStaysDone()
    {
        for (var i = 0; i < 3; i++)
        {
            await _vault.RequestAsync(_vault.Jonas, 100m);
        }

        using var cancellation = new CancellationTokenSource();
        _harness.Notifier.OnNotify = cancellation.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(Expiry, cancellation.Token));

        Assert.Equal(1, await _harness.QueryAsync(db => db.Withdrawals.CountAsync(w => w.Status == WithdrawalStatus.Expired)));
        Assert.Equal(1_650m, await _vault.AvailableAsync());
    }

    [Fact]
    public void Job_HasAStableName_AndRunsEveryFiveMinutes()
    {
        using var scope = _harness.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<WithdrawalExpiryJob>();

        Assert.Equal("vault-withdrawal-expiry", job.Name);
        Assert.Equal((JobScheduleKind.Interval, TimeSpan.FromMinutes(5)), (job.Schedule.Kind, job.Schedule.Interval));
    }
}
