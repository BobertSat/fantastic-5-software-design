namespace EuroGlobe.Vaults.Domain.Withdrawals;

public sealed class WithdrawalApproval
{
    private WithdrawalApproval()
    {
    }

    internal WithdrawalApproval(Guid requestId, Guid userId, WithdrawalDecision decision, DateTimeOffset at)
    {
        RequestId = requestId;
        UserId = userId;
        Decision = decision;
        At = at;
    }

    public Guid RequestId { get; private set; }

    public Guid UserId { get; private set; }

    public WithdrawalDecision Decision { get; private set; }

    public DateTimeOffset At { get; private set; }

    // The initiator's implicit approval becomes a reject when they cancel their own request (ADR-V003).
    internal void ChangeTo(WithdrawalDecision decision, DateTimeOffset at)
    {
        Decision = decision;
        At = at;
    }
}
