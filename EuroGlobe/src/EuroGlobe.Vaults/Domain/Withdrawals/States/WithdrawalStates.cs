namespace EuroGlobe.Vaults.Domain.Withdrawals.States;

// The states hold no data, so one instance of each is shared.
internal static class WithdrawalStates
{
    private static readonly IWithdrawalState Pending = new PendingState();
    private static readonly IWithdrawalState Executed = new ExecutedState();
    private static readonly IWithdrawalState Rejected = new RejectedState();
    private static readonly IWithdrawalState Expired = new ExpiredState();

    public static IWithdrawalState For(WithdrawalStatus status) => status switch
    {
        WithdrawalStatus.Pending => Pending,
        WithdrawalStatus.Executed => Executed,
        WithdrawalStatus.Rejected => Rejected,
        WithdrawalStatus.Expired => Expired,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown withdrawal status."),
    };
}
