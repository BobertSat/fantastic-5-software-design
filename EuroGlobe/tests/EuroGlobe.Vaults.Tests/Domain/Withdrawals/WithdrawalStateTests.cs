using EuroGlobe.Vaults.Domain;
using EuroGlobe.Vaults.Domain.Withdrawals;
using EuroGlobe.Vaults.Domain.Withdrawals.States;
using static EuroGlobe.Vaults.Tests.Domain.Withdrawals.WithdrawalRequestTests;

namespace EuroGlobe.Vaults.Tests.Domain.Withdrawals;

public sealed class WithdrawalStateTests
{
    private static readonly Guid Laura = Guid.NewGuid();
    private static readonly Guid Tomas = Guid.NewGuid();

    private static string ConflictCode(Action action) => Assert.Throws<VaultConflictException>(action).Code;

    [Fact]
    public void Approve_NewMember_AddsVote_StaysPending()
    {
        var request = NewRequest();

        request.Approve(Laura, Now.AddHours(1));

        Assert.Equal((WithdrawalStatus.Pending, 2), (request.Status, request.ApprovalCount));
        Assert.Equal((WithdrawalDecision.Approve, Now.AddHours(1)), (request.VoteOf(Laura)!.Decision, request.VoteOf(Laura)!.At));
    }

    [Fact]
    public void Approve_Twice_IsAlreadyVoted()
    {
        var request = NewRequest();
        request.Approve(Laura, Now);

        Assert.Equal(VaultErrorCodes.AlreadyVoted, ConflictCode(() => request.Approve(Laura, Now)));
        Assert.Equal(2, request.ApprovalCount);
    }

    [Fact]
    public void Approve_ByInitiator_Still409()
    {
        var request = NewRequest();

        Assert.Equal(VaultErrorCodes.AlreadyVoted, ConflictCode(() => request.Approve(Jonas, Now)));
        Assert.Equal(1, request.ApprovalCount);
    }

    [Fact]
    public void Reject_ByMember_IsRejected_WithDecidedAt()
    {
        var request = NewRequest();

        request.Reject(Laura, Now.AddHours(2));

        Assert.Equal((WithdrawalStatus.Rejected, (DateTimeOffset?)Now.AddHours(2), (string?)null), (request.Status, request.DecidedAt, request.FailureReason));
        Assert.Equal(WithdrawalDecision.Reject, request.VoteOf(Laura)!.Decision);
    }

    [Fact]
    public void Reject_ByInitiator_CancelsTheRequest()
    {
        var request = NewRequest();

        request.Reject(Jonas, Now.AddMinutes(5));

        Assert.Equal(WithdrawalStatus.Rejected, request.Status);
        var vote = Assert.Single(request.Approvals);
        Assert.Equal((Jonas, WithdrawalDecision.Reject, Now.AddMinutes(5)), (vote.UserId, vote.Decision, vote.At));
        Assert.Equal(0, request.ApprovalCount);
    }

    [Fact]
    public void Reject_AfterOwnApprove_IsAlreadyVoted_ForAnyoneButTheInitiator()
    {
        var request = NewRequest();
        request.Approve(Laura, Now);

        Assert.Equal(VaultErrorCodes.AlreadyVoted, ConflictCode(() => request.Reject(Laura, Now)));
        Assert.Equal(WithdrawalStatus.Pending, request.Status);
    }

    [Fact]
    public void MarkExecuted_Pending_IsExecuted()
    {
        var request = NewRequest();
        request.Approve(Laura, Now);

        request.MarkExecuted(Now.AddMinutes(1));

        Assert.Equal((WithdrawalStatus.Executed, (DateTimeOffset?)Now.AddMinutes(1)), (request.Status, request.DecidedAt));
    }

    [Fact]
    public void Fail_Pending_IsRejectedWithTheReason()
    {
        var request = NewRequest();

        request.Fail("Insufficient reserved funds", Now);

        Assert.Equal((WithdrawalStatus.Rejected, "Insufficient reserved funds"), (request.Status, request.FailureReason));
        Assert.Throws<ArgumentException>(() => NewRequest().Fail(" ", Now));
    }

    [Fact]
    public void Expire_ExactlyAtExpiresAt_IsExpired()
    {
        var request = NewRequest();

        request.Expire(request.ExpiresAt);

        Assert.Equal((WithdrawalStatus.Expired, (DateTimeOffset?)request.ExpiresAt), (request.Status, request.DecidedAt));
    }

    [Fact]
    public void Expire_OneTickBefore_IsNotYetExpired()
    {
        var request = NewRequest();

        Assert.Equal(VaultErrorCodes.NotYetExpired, ConflictCode(() => request.Expire(request.ExpiresAt.AddTicks(-1))));
        Assert.Equal(WithdrawalStatus.Pending, request.Status);
    }

    [Fact]
    public void Approve_And_Reject_ExactlyAtExpiresAt_AreWithdrawalExpired()
    {
        var request = NewRequest();

        Assert.Equal(VaultErrorCodes.WithdrawalExpired, ConflictCode(() => request.Approve(Laura, request.ExpiresAt)));
        Assert.Equal(VaultErrorCodes.WithdrawalExpired, ConflictCode(() => request.Reject(Laura, request.ExpiresAt)));
        Assert.False(request.HasVoted(Laura));
    }

    [Fact]
    public void Approve_OneTickBeforeExpiry_IsAllowed()
    {
        var request = NewRequest();

        request.Approve(Laura, request.ExpiresAt.AddTicks(-1));

        Assert.Equal(2, request.ApprovalCount);
    }

    public static TheoryData<string> Endings => new() { "executed", "rejected", "failed", "expired" };

    [Theory]
    [MemberData(nameof(Endings))]
    public void ClosedRequest_RefusesEveryAction(string ending)
    {
        var request = NewRequest();
        switch (ending)
        {
            case "executed": request.MarkExecuted(Now); break;
            case "rejected": request.Reject(Laura, Now); break;
            case "failed": request.Fail("Chain stopped", Now); break;
            default: request.Expire(request.ExpiresAt); break;
        }

        var status = request.Status;
        var actions = new Action[]
        {
            () => request.Approve(Tomas, Now),
            () => request.Reject(Tomas, Now),
            () => request.Expire(request.ExpiresAt.AddDays(1)),
            () => request.MarkExecuted(Now),
            () => request.Fail("again", Now),
        };

        Assert.All(actions, a => Assert.Equal(VaultErrorCodes.InvalidWithdrawalState, ConflictCode(a)));
        Assert.Equal(status, request.Status);
        Assert.False(request.HasVoted(Tomas));
    }

    [Theory]
    [InlineData(WithdrawalStatus.Pending, typeof(PendingState))]
    [InlineData(WithdrawalStatus.Executed, typeof(ExecutedState))]
    [InlineData(WithdrawalStatus.Rejected, typeof(RejectedState))]
    [InlineData(WithdrawalStatus.Expired, typeof(ExpiredState))]
    public void States_For_ReturnsTheMatchingState(WithdrawalStatus status, Type type)
    {
        var state = WithdrawalStates.For(status);

        Assert.IsType(type, state);
        Assert.Equal(status, state.Status);
    }

    [Fact]
    public void States_For_UnknownStatus_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WithdrawalStates.For((WithdrawalStatus)99));
    }
}
