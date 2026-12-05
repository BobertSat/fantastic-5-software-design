namespace EuroGlobe.Investments.Domain;

// What happened to the round-up of one card payment (ADR-I006). The transaction id is the key, so a replayed
// PaymentCompleted can't claim the same payment twice, and the account is never charged twice.
//
// Pending --charge--> Charged --invest--> Completed
//    |
//    +--> Skipped (expected reason, no money taken) / Failed (technical reason, no money taken)
public class RoundUpReceipt
{
    public const int MaxCodeLength = 40;

    public Guid TransactionId { get; private set; }
    public Guid UserId { get; private set; }
    public decimal RoundedAmountEur { get; private set; }
    public decimal AmountEur { get; private set; }
    public RoundUpStatus Status { get; private set; }
    public string? ReasonCode { get; private set; }
    public Guid? AccountId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private RoundUpReceipt(Guid transactionId, Guid userId, decimal roundedAmountEur, decimal amountEur, DateTimeOffset createdAt)
    {
        TransactionId = transactionId;
        UserId = userId;
        RoundedAmountEur = roundedAmountEur;
        AmountEur = amountEur;
        Status = RoundUpStatus.Pending;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    // amountEur is the round-up after the user's multiplier: what will be charged and invested.
    public static RoundUpReceipt Claim(Guid transactionId, Guid userId, decimal roundedAmountEur, decimal amountEur, DateTimeOffset now)
    {
        if (transactionId == Guid.Empty)
        {
            throw new ArgumentException("Transaction id is required.", nameof(transactionId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User id is required.", nameof(userId));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(roundedAmountEur);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amountEur);

        return new RoundUpReceipt(transactionId, userId, roundedAmountEur, amountEur, now);
    }

    public void MarkCharged(Guid accountId, DateTimeOffset now)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("Account id is required.", nameof(accountId));
        }

        Require(RoundUpStatus.Pending);
        Status = RoundUpStatus.Charged;
        AccountId = accountId;
        UpdatedAt = now;
    }

    public void MarkCompleted(DateTimeOffset now)
    {
        Require(RoundUpStatus.Charged);
        Status = RoundUpStatus.Completed;
        ReasonCode = null;
        UpdatedAt = now;
    }

    // No money was taken for an expected reason, e.g. INSUFFICIENT_FUNDS.
    public void MarkSkipped(string reasonCode, DateTimeOffset now) => End(RoundUpStatus.Skipped, reasonCode, now);

    // No money was taken because something broke, e.g. PRICE_UNAVAILABLE.
    public void MarkFailed(string reasonCode, DateTimeOffset now) => End(RoundUpStatus.Failed, reasonCode, now);

    // The money was taken, but the orders could not be saved: stays Charged so it can be finished later.
    public void MarkInvestingFailed(string reasonCode, DateTimeOffset now)
    {
        Require(RoundUpStatus.Charged);
        ReasonCode = ValidCode(reasonCode);
        UpdatedAt = now;
    }

    private void End(RoundUpStatus status, string reasonCode, DateTimeOffset now)
    {
        Require(RoundUpStatus.Pending);
        Status = status;
        ReasonCode = ValidCode(reasonCode);
        UpdatedAt = now;
    }

    private void Require(RoundUpStatus expected)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException($"Round-up {TransactionId} is {Status}, not {expected}.");
        }
    }

    private static string ValidCode(string reasonCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);

        if (reasonCode.Length > MaxCodeLength)
        {
            throw new ArgumentException($"Reason code can have at most {MaxCodeLength} characters.", nameof(reasonCode));
        }

        return reasonCode;
    }
}

public enum RoundUpStatus
{
    Pending,
    Charged,
    Completed,
    Skipped,
    Failed
}
