namespace EuroGlobe.Contracts.Events;

/// <summary>
/// A card purchase was charged. <paramref name="AccountId"/> is the account the card belongs to, so the round-up is
/// charged where the purchase was; it is optional so older publishers and tests still compile.
/// </summary>
public sealed record PaymentCompleted(
    Guid TransactionId,
    Guid UserId,
    decimal Amount,
    decimal RoundedAmount,
    string Currency,
    Guid? AccountId = null
);
