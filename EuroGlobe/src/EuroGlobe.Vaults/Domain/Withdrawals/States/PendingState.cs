namespace EuroGlobe.Vaults.Domain.Withdrawals.States;

internal sealed class PendingState : IWithdrawalState
{
    public WithdrawalStatus Status => WithdrawalStatus.Pending;

    public void Approve(WithdrawalRequest request, Guid userId, DateTimeOffset now)
    {
        RequireNotExpired(request, now);
        if (request.HasVoted(userId))
        {
            throw AlreadyVoted();
        }

        request.AddVote(userId, WithdrawalDecision.Approve, now);
    }

    public void Reject(WithdrawalRequest request, Guid userId, DateTimeOffset now)
    {
        RequireNotExpired(request, now);
        var vote = request.VoteOf(userId);
        if (vote is null)
        {
            request.AddVote(userId, WithdrawalDecision.Reject, now);
        }
        else if (userId == request.RequestedBy && vote.Decision == WithdrawalDecision.Approve)
        {
            // The only second vote allowed: the initiator cancels their own request.
            vote.ChangeTo(WithdrawalDecision.Reject, now);
        }
        else
        {
            throw AlreadyVoted();
        }

        request.Close(WithdrawalStatus.Rejected, now);
    }

    public void Expire(WithdrawalRequest request, DateTimeOffset now)
    {
        if (!request.IsExpiredAt(now))
        {
            throw new VaultConflictException(VaultErrorCodes.NotYetExpired, $"The request expires at {request.ExpiresAt:O}.");
        }

        request.Close(WithdrawalStatus.Expired, now);
    }

    public void MarkExecuted(WithdrawalRequest request, DateTimeOffset now) => request.Close(WithdrawalStatus.Executed, now);

    public void Fail(WithdrawalRequest request, string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        request.Close(WithdrawalStatus.Rejected, now, reason);
    }

    private static void RequireNotExpired(WithdrawalRequest request, DateTimeOffset now)
    {
        if (request.IsExpiredAt(now))
        {
            throw new VaultConflictException(VaultErrorCodes.WithdrawalExpired, "The 24 hours to approve this request are over.");
        }
    }

    private static VaultConflictException AlreadyVoted() =>
        new(VaultErrorCodes.AlreadyVoted, "You have already voted on this request.");
}
