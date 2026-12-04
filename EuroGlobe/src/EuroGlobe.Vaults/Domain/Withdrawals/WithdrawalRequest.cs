using EuroGlobe.Vaults.Domain.Withdrawals.States;

namespace EuroGlobe.Vaults.Domain.Withdrawals;

/// <summary>
/// A request to pay money out of a vault (spec §4.3, SCR-17–19). What each action does depends on the
/// request's status, through the State pattern in <see cref="WithdrawalStates"/> (ADR-V003).
/// </summary>
public sealed class WithdrawalRequest
{
    public const int MaxReasonLength = 140;
    public const int MaxFailureReasonLength = 500;

    private readonly List<WithdrawalApproval> _approvals = [];

    private WithdrawalRequest()
    {
    }

    public Guid Id { get; private set; }

    public Guid VaultId { get; private set; }

    public Guid RequestedBy { get; private set; }

    public decimal Amount { get; private set; }

    public string ToIban { get; private set; } = "";

    public string Reason { get; private set; } = "";

    public WithdrawalStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? FailureReason { get; private set; }

    public IReadOnlyList<WithdrawalApproval> Approvals => _approvals;

    public int ApprovalCount => _approvals.Count(a => a.Decision == WithdrawalDecision.Approve);

    // The initiator's request is their approval, so a new request already has one (spec §9.3 "approvals": 1).
    public static WithdrawalRequest Create(
        Guid vaultId,
        Guid requestedBy,
        decimal amount,
        string? toIban,
        string? reason,
        DateTimeOffset now,
        TimeSpan expiry)
    {
        if (vaultId == Guid.Empty || requestedBy == Guid.Empty)
        {
            throw new ArgumentException("The vault and the requesting member must be known.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(expiry, TimeSpan.Zero);

        var errors = new Dictionary<string, string[]>();
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            errors["amount"] = ["Must be above 0 with at most 2 decimal places."];
        }

        if (!Iban.IsValid(toIban))
        {
            errors["toIban"] = ["Must be a valid IBAN."];
        }

        var trimmedReason = reason?.Trim();
        if (string.IsNullOrEmpty(trimmedReason) || trimmedReason.Length > MaxReasonLength)
        {
            errors["reason"] = [$"Must be 1 to {MaxReasonLength} characters."];
        }

        if (errors.Count > 0)
        {
            throw new VaultValidationException(errors);
        }

        var request = new WithdrawalRequest
        {
            Id = Guid.CreateVersion7(),
            VaultId = vaultId,
            RequestedBy = requestedBy,
            Amount = amount,
            ToIban = Iban.Normalize(toIban!),
            Reason = trimmedReason!,
            Status = WithdrawalStatus.Pending,
            CreatedAt = now,
            ExpiresAt = now + expiry,
        };
        request.AddVote(requestedBy, WithdrawalDecision.Approve, now);
        return request;
    }

    public WithdrawalApproval? VoteOf(Guid userId) => _approvals.FirstOrDefault(a => a.UserId == userId);

    public bool HasVoted(Guid userId) => VoteOf(userId) is not null;

    // Exactly at ExpiresAt the 24 hours are over.
    public bool IsExpiredAt(DateTimeOffset now) => now >= ExpiresAt;

    public void Approve(Guid userId, DateTimeOffset now) => State.Approve(this, userId, now);

    public void Reject(Guid userId, DateTimeOffset now) => State.Reject(this, userId, now);

    public void Expire(DateTimeOffset now) => State.Expire(this, now);

    public void MarkExecuted(DateTimeOffset now) => State.MarkExecuted(this, now);

    // The approval chain refused the payout: Rejected, with the chain's reason.
    public void Fail(string reason, DateTimeOffset now) => State.Fail(this, reason, now);

    private IWithdrawalState State => WithdrawalStates.For(Status);

    internal void AddVote(Guid userId, WithdrawalDecision decision, DateTimeOffset now) =>
        _approvals.Add(new WithdrawalApproval(Id, userId, decision, now));

    internal void Close(WithdrawalStatus status, DateTimeOffset now, string? failureReason = null)
    {
        Status = status;
        DecidedAt = now;
        FailureReason = failureReason is null ? null : failureReason[..Math.Min(failureReason.Length, MaxFailureReasonLength)];
    }
}
