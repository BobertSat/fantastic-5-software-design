namespace EuroGlobe.Vaults.Domain.Withdrawals.States;

// Executed, Rejected and Expired are final: every action is refused with 409.
internal abstract class ClosedState : IWithdrawalState
{
    public abstract WithdrawalStatus Status { get; }

    public void Approve(WithdrawalRequest request, Guid userId, DateTimeOffset now) => throw Refuse("approve");

    public void Reject(WithdrawalRequest request, Guid userId, DateTimeOffset now) => throw Refuse("reject");

    public void Expire(WithdrawalRequest request, DateTimeOffset now) => throw Refuse("expire");

    public void MarkExecuted(WithdrawalRequest request, DateTimeOffset now) => throw Refuse("execute");

    public void Fail(WithdrawalRequest request, string reason, DateTimeOffset now) => throw Refuse("fail");

    private VaultConflictException Refuse(string action) =>
        new(VaultErrorCodes.InvalidWithdrawalState, $"Cannot {action} a withdrawal that is {Status}.");
}

internal sealed class ExecutedState : ClosedState
{
    public override WithdrawalStatus Status => WithdrawalStatus.Executed;
}

internal sealed class RejectedState : ClosedState
{
    public override WithdrawalStatus Status => WithdrawalStatus.Rejected;
}

internal sealed class ExpiredState : ClosedState
{
    public override WithdrawalStatus Status => WithdrawalStatus.Expired;
}
