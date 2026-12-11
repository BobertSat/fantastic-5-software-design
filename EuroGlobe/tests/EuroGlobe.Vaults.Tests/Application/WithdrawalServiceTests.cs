using EuroGlobe.Vaults.Application;
using EuroGlobe.Vaults.Application.Withdrawals;
using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Tests.Postgres;
using EuroGlobe.Vaults.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace EuroGlobe.Vaults.Tests.Application;

[Collection(PostgresCollection.Name)]
public sealed class WithdrawalServiceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private VaultsHarness _harness = null!;
    private VaultScenario _vault = null!;

    public async Task InitializeAsync()
    {
        _harness = new VaultsHarness(await postgres.CreateDatabaseAsync());
        _vault = await new VaultScenario(_harness).ActiveAsync();
    }

    public async Task DisposeAsync() => await _harness.DisposeAsync();

    private static async Task<object> CaptureAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return (await action())!;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static async Task<string> CodeOf<TException>(Func<Task> action)
        where TException : VaultException =>
        (await Assert.ThrowsAsync<TException>(action)).Code;

    [Fact]
    public async Task Create_ReservesAndSavesPending_ApprovalsOne_NotifiesTheOthers_Audits()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        Assert.Equal((WithdrawalStatus.Pending, 1, 2, VaultsHarness.Now.AddHours(24)), (created.Status, created.Approvals, created.Required, created.ExpiresAt));
        Assert.Equal((1_850m, 950m), (await _vault.BalanceAsync(), await _vault.AvailableAsync()));
        var stored = await _vault.LoadAsync(created.Id);
        Assert.Equal((_vault.Jonas, 900m, VaultScenario.ToIban, "Nov 2026 rent"), (stored.RequestedBy, stored.Amount, stored.ToIban, stored.Reason));
        Assert.Equal(_vault.Jonas, Assert.Single(stored.Approvals).UserId);
        var notice = Assert.Single(_harness.Notifier.Sent);
        Assert.Equal((VaultNotificationKind.WithdrawalCreated, created.Id), (notice.Kind, notice.WithdrawalId));
        Assert.Equal(new[] { _vault.Laura, _vault.Tomas }.Order(), notice.Recipients.Order());
        var audit = _harness.Audit.Entries[^1];
        Assert.Equal(("VAULT_WITHDRAWAL_REQUESTED", "VaultWithdrawal", created.Id.ToString()), (audit.Action, audit.EntityType, audit.EntityId));
    }

    [Fact]
    public async Task Create_WrongTotp_Is403_NothingReserved()
    {
        Assert.Equal(VaultErrorCodes.InvalidTotp, await CodeOf<VaultForbiddenException>(() => _vault.RequestAsync(_vault.Jonas, totp: "000000")));

        Assert.Equal(1_850m, await _vault.AvailableAsync());
        Assert.Equal(0, await _harness.QueryAsync(db => db.Withdrawals.CountAsync()));
    }

    [Fact]
    public async Task Create_AboveAvailable_Is422_NothingReserved()
    {
        Assert.Equal(VaultErrorCodes.InsufficientFunds, await CodeOf<VaultRuleViolationException>(() => _vault.RequestAsync(_vault.Jonas, 1_850.01m)));

        Assert.Equal(1_850m, await _vault.AvailableAsync());
    }

    [Fact]
    public async Task Create_TwoAtOnceOverAvailable_OnlyOneIsReserved()
    {
        var results = await Task.WhenAll(
            Task.Run(() => CaptureAsync(() => _vault.RequestAsync(_vault.Jonas, 1_000m))),
            Task.Run(() => CaptureAsync(() => _vault.RequestAsync(_vault.Jonas, 1_000m))));

        Assert.Single(results, r => r is WithdrawalCreatedView);
        Assert.Single(results, r => r is VaultRuleViolationException { Code: VaultErrorCodes.InsufficientFunds });
        Assert.Equal(850m, await _vault.AvailableAsync());
        Assert.Equal(1, await _harness.QueryAsync(db => db.Withdrawals.CountAsync()));
    }

    [Fact]
    public async Task Create_ByNonMemberOrInvitedUser_IsNotFound()
    {
        var invited = Guid.NewGuid();
        var forming = await _harness.AsAsync(_vault.Jonas, s => s.CreateAsync(new CreateVaultRequest("Other", "EUR", [invited], null)));

        await Assert.ThrowsAsync<VaultNotFoundException>(() => _vault.RequestAsync(Guid.NewGuid()));
        _harness.CurrentUser.UserId = invited;
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.RunAsync<IWithdrawalService, WithdrawalCreatedView>(s =>
            s.CreateAsync(forming.Id, new CreateWithdrawalRequest(1m, VaultScenario.ToIban, "x", FakeScaService.ValidCode))));
    }

    [Fact]
    public async Task Create_VaultStillForming_Is409()
    {
        var forming = await _harness.AsAsync(_vault.Jonas, s => s.CreateAsync(new CreateVaultRequest("Other", "EUR", [], null)));

        var code = await CodeOf<VaultConflictException>(() => _harness.RunAsync<IWithdrawalService, WithdrawalCreatedView>(s =>
            s.CreateAsync(forming.Id, new CreateWithdrawalRequest(1m, VaultScenario.ToIban, "x", FakeScaService.ValidCode))));

        Assert.Equal(VaultErrorCodes.InvalidVaultState, code);
    }

    [Fact]
    public async Task Create_ToTheVaultsOwnIban_Or_InvalidFields_Is400()
    {
        var iban = (await _harness.AsAsync(_vault.Jonas, s => s.GetAsync(_vault.VaultId))).Iban!;

        await Assert.ThrowsAsync<VaultValidationException>(() => _vault.RequestAsync(_vault.Jonas, toIban: iban));
        await Assert.ThrowsAsync<VaultValidationException>(() => _vault.RequestAsync(_vault.Jonas, amount: 0m));
        Assert.Equal(1_850m, await _vault.AvailableAsync());
    }

    [Fact]
    public async Task Create_AccountUnavailable_Is422()
    {
        _harness.Gateway.Failing.Add("Reserve");

        Assert.Equal(VaultErrorCodes.VaultAccountUnavailable, await CodeOf<VaultRuleViolationException>(() => _vault.RequestAsync(_vault.Jonas)));
    }

    [Fact]
    public async Task Create_SaveFails_ReservationIsReleased()
    {
        await _harness.QueryAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE vaults.withdrawal_requests ADD CONSTRAINT test_fail CHECK (amount < 100)"));

        await Assert.ThrowsAsync<DbUpdateException>(() => _vault.RequestAsync(_vault.Jonas));

        Assert.Equal(1_850m, await _vault.AvailableAsync());
    }

    [Fact]
    public async Task Approve_ReachingTheThreshold_ExecutesOnce_ReferenceIsTheRequestId()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        var result = await _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Approve);

        Assert.Equal((WithdrawalStatus.Executed, 2, 2, (string?)null, (ChainStep?)null),
            (result.Status, result.Approvals, result.Required, result.FailureReason, result.FailedStep));
        var payout = Assert.Single(_harness.Gateway.Inner.Payouts);
        Assert.Equal((_vault.AccountId, VaultScenario.ToIban, 900m, created.Id), (payout.AccountId, payout.ToIban, payout.Amount, payout.Reference));
        Assert.Equal((950m, 950m), (await _vault.BalanceAsync(), await _vault.AvailableAsync()));
        var stored = await _vault.LoadAsync(created.Id);
        Assert.Equal((WithdrawalStatus.Executed, (DateTimeOffset?)VaultsHarness.Now), (stored.Status, stored.DecidedAt));
        Assert.Equal(new[] { "VAULT_WITHDRAWAL_APPROVED", "VAULT_WITHDRAWAL_EXECUTED" }, _harness.Audit.Actions.TakeLast(2));
        Assert.Equal(VaultNotificationKind.WithdrawalExecuted, _harness.Notifier.Sent[^1].Kind);
        Assert.Equal(3, _harness.Notifier.Sent[^1].Recipients.Count);
    }

    [Fact]
    public async Task Approve_BelowThreshold_StaysPending()
    {
        var harness = new VaultsHarness(await postgres.CreateDatabaseAsync());
        await using var _ = harness;
        var extra = Guid.NewGuid();
        var vault = await new VaultScenario(harness).ActiveAsync(threshold: 3, extraMembers: extra);
        var created = await vault.RequestAsync(vault.Jonas);

        var result = await vault.VoteAsync(vault.Laura, created.Id, WithdrawalDecision.Approve);

        Assert.Equal((WithdrawalStatus.Pending, 2, 3), (result.Status, result.Approvals, result.Required));
        Assert.Empty(harness.Gateway.Inner.Payouts);
        Assert.Equal((WithdrawalStatus.Executed, 3), await vault.VoteAsync(extra, created.Id, WithdrawalDecision.Approve) is var r ? (r.Status, r.Approvals) : default);
    }

    [Fact]
    public async Task TwoApprovalsAtOnce_PayOutExactlyOnce_AndTheOtherGets409()
    {
        await _harness.Gateway.Inner.DepositAsync(_vault.AccountId, 5_000m);
        var target = await _vault.RequestAsync(_vault.Jonas);
        var other = await _vault.RequestAsync(_vault.Jonas);
        // Holds the first approval inside its row lock while the second arrives.
        _harness.Gateway.TransferDelay = TimeSpan.FromMilliseconds(300);

        var results = await Task.WhenAll(
            Task.Run(() => CaptureAsync(() => _vault.VoteAsync(_vault.Laura, target.Id, WithdrawalDecision.Approve))),
            Task.Run(() => CaptureAsync(() => _vault.VoteAsync(_vault.Tomas, target.Id, WithdrawalDecision.Approve))));

        Assert.Single(results, r => r is WithdrawalDecisionView { Status: WithdrawalStatus.Executed });
        Assert.Single(results, r => r is VaultConflictException { Code: VaultErrorCodes.InvalidWithdrawalState });
        Assert.Equal(target.Id, Assert.Single(_harness.Gateway.Inner.Payouts).Reference);
        Assert.Equal(WithdrawalStatus.Pending, (await _vault.LoadAsync(other.Id)).Status);
    }

    [Fact]
    public async Task Reject_ByMember_ReleasesTheReservation()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        var result = await _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Reject);

        Assert.Equal((WithdrawalStatus.Rejected, 1), (result.Status, result.Approvals));
        Assert.Equal(1_850m, await _vault.AvailableAsync());
        Assert.Empty(_harness.Gateway.Inner.Payouts);
        Assert.Equal("VAULT_WITHDRAWAL_REJECTED", _harness.Audit.Actions[^1]);
        Assert.Equal(VaultNotificationKind.WithdrawalRejected, _harness.Notifier.Sent[^1].Kind);
    }

    [Fact]
    public async Task Reject_ByInitiator_CancelsAndReleases()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        var result = await _vault.VoteAsync(_vault.Jonas, created.Id, WithdrawalDecision.Reject);

        Assert.Equal((WithdrawalStatus.Rejected, 0), (result.Status, result.Approvals));
        Assert.Equal(1_850m, await _vault.AvailableAsync());
        var vote = Assert.Single((await _vault.LoadAsync(created.Id)).Approvals);
        Assert.Equal((_vault.Jonas, WithdrawalDecision.Reject), (vote.UserId, vote.Decision));
        Assert.Equal(("VAULT_WITHDRAWAL_REJECTED", "Cancelled by the member who requested it"), (_harness.Audit.Entries[^1].Action, _harness.Audit.Entries[^1].Details));
    }

    [Fact]
    public async Task Approve_ByInitiator_Still409()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        Assert.Equal(VaultErrorCodes.AlreadyVoted, await CodeOf<VaultConflictException>(() => _vault.VoteAsync(_vault.Jonas, created.Id, WithdrawalDecision.Approve)));
        Assert.Equal(WithdrawalStatus.Pending, (await _vault.LoadAsync(created.Id)).Status);
    }

    [Fact]
    public async Task ChainFails_RejectedWithTheReason_ReservationReleased()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);
        _harness.Gateway.Failing.Add("Transfer");

        var result = await _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Approve);

        Assert.Equal(WithdrawalStatus.Rejected, result.Status);
        Assert.Equal("ExecutePaymentHandler: The payment was refused: Transfer failed in the test.", result.FailureReason);
        Assert.Equal(ChainStep.Payment, result.FailedStep);
        _harness.CurrentUser.UserId = _vault.Tomas;
        var stored = await _harness.RunAsync<IWithdrawalService, WithdrawalView>(s => s.GetAsync(_vault.VaultId, created.Id));
        Assert.Equal(ChainStep.Payment, stored.FailedStep);
        Assert.Equal((1_850m, 1_850m), (await _vault.BalanceAsync(), await _vault.AvailableAsync()));
        Assert.Equal("VAULT_WITHDRAWAL_FAILED", _harness.Audit.Actions[^1]);
    }

    [Fact]
    public async Task Reject_ReleaseFails_Is422_AndNothingIsSaved()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);
        _harness.Gateway.Failing.Add("Release");

        Assert.Equal(VaultErrorCodes.VaultAccountUnavailable,
            await CodeOf<VaultRuleViolationException>(() => _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Reject)));

        var stored = await _vault.LoadAsync(created.Id);
        Assert.Equal((WithdrawalStatus.Pending, 1), (stored.Status, stored.Approvals.Count));
    }

    [Fact]
    public async Task Vote_Twice_Is409()
    {
        var harness = new VaultsHarness(await postgres.CreateDatabaseAsync());
        await using var _ = harness;
        var vault = await new VaultScenario(harness).ActiveAsync(threshold: 3, extraMembers: Guid.NewGuid());
        var created = await vault.RequestAsync(vault.Jonas);
        await vault.VoteAsync(vault.Laura, created.Id, WithdrawalDecision.Approve);

        Assert.Equal(VaultErrorCodes.AlreadyVoted, await CodeOf<VaultConflictException>(() => vault.VoteAsync(vault.Laura, created.Id, WithdrawalDecision.Reject)));
    }

    [Fact]
    public async Task Vote_WrongTotp_Is403_NoVoteNoMoney()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);

        Assert.Equal(VaultErrorCodes.InvalidTotp,
            await CodeOf<VaultForbiddenException>(() => _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Approve, "000000")));

        Assert.Single((await _vault.LoadAsync(created.Id)).Approvals);
        Assert.Empty(_harness.Gateway.Inner.Payouts);
    }

    [Fact]
    public async Task Vote_AfterExpiry_ExpiresItNow_ReleasesFunds_And409()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);
        _harness.Clock.Advance(TimeSpan.FromHours(24));

        Assert.Equal(VaultErrorCodes.WithdrawalExpired,
            await CodeOf<VaultConflictException>(() => _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Approve)));

        var stored = await _vault.LoadAsync(created.Id);
        Assert.Equal((WithdrawalStatus.Expired, 1), (stored.Status, stored.Approvals.Count));
        Assert.Equal(1_850m, await _vault.AvailableAsync());
        Assert.Equal("VAULT_WITHDRAWAL_EXPIRED", _harness.Audit.Actions[^1]);
        Assert.Equal(VaultNotificationKind.WithdrawalExpired, _harness.Notifier.Sent[^1].Kind);
    }

    [Fact]
    public async Task Vote_OnExecuted_Is409()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);
        await _vault.VoteAsync(_vault.Laura, created.Id, WithdrawalDecision.Approve);

        Assert.Equal(VaultErrorCodes.InvalidWithdrawalState,
            await CodeOf<VaultConflictException>(() => _vault.VoteAsync(_vault.Tomas, created.Id, WithdrawalDecision.Reject)));
        Assert.Single(_harness.Gateway.Inner.Payouts);
    }

    [Fact]
    public async Task Vote_NonMember_Or_OtherVaultsWithdrawal_Or_NoDecision_IsRefused()
    {
        var created = await _vault.RequestAsync(_vault.Jonas);
        var otherHarnessVault = await new VaultScenario(_harness).ActiveAsync();

        await Assert.ThrowsAsync<VaultNotFoundException>(() => _vault.VoteAsync(Guid.NewGuid(), created.Id, WithdrawalDecision.Approve));
        Assert.Equal(VaultErrorCodes.WithdrawalNotFound,
            await CodeOf<VaultNotFoundException>(() => otherHarnessVault.VoteAsync(otherHarnessVault.Laura, created.Id, WithdrawalDecision.Approve)));
        _harness.CurrentUser.UserId = _vault.Laura;
        await Assert.ThrowsAsync<VaultValidationException>(() => _harness.RunAsync<IWithdrawalService, WithdrawalDecisionView>(s =>
            s.DecideAsync(_vault.VaultId, created.Id, null, FakeScaService.ValidCode)));
    }

    [Fact]
    public async Task NotifierFailure_DoesNotUndoTheResult()
    {
        _harness.Notifier.Throw = true;

        var created = await _vault.RequestAsync(_vault.Jonas);

        Assert.Equal(WithdrawalStatus.Pending, (await _vault.LoadAsync(created.Id)).Status);
    }

    [Fact]
    public async Task List_And_Get_ForActiveMembersOnly()
    {
        var first = await _vault.RequestAsync(_vault.Jonas, 100m);
        _harness.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await _vault.RequestAsync(_vault.Laura, 200m);
        _harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await _vault.VoteAsync(_vault.Tomas, second.Id, WithdrawalDecision.Approve);

        _harness.CurrentUser.UserId = _vault.Tomas;
        var list = await _harness.RunAsync<IWithdrawalService, IReadOnlyList<WithdrawalView>>(s => s.ListAsync(_vault.VaultId));
        var one = await _harness.RunAsync<IWithdrawalService, WithdrawalView>(s => s.GetAsync(_vault.VaultId, second.Id));
        _harness.CurrentUser.UserId = Guid.NewGuid();

        Assert.Equal(new[] { second.Id, first.Id }, list.Select(w => w.Id));
        Assert.Equal((WithdrawalStatus.Executed, 2, 200m), (one.Status, one.Approvals, one.Amount));
        Assert.Equal(new[] { _vault.Laura, _vault.Tomas }, one.Votes.Select(v => v.UserId));
        await Assert.ThrowsAsync<VaultNotFoundException>(() => _harness.RunAsync<IWithdrawalService, IReadOnlyList<WithdrawalView>>(s => s.ListAsync(_vault.VaultId)));
        _harness.CurrentUser.UserId = _vault.Tomas;
        Assert.Equal(VaultErrorCodes.WithdrawalNotFound, await CodeOf<VaultNotFoundException>(() =>
            _harness.RunAsync<IWithdrawalService, WithdrawalView>(s => s.GetAsync(_vault.VaultId, Guid.NewGuid()))));
    }
}
