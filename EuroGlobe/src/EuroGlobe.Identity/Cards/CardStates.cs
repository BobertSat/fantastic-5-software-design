namespace EuroGlobe.Identity.Cards;

/// <summary>
/// State pattern (spec Table 11.1 "Card management: State"): what a card may do depends on its status. Each state
/// answers the transitions it allows; the others throw <see cref="InvalidCardStateException"/> (409).
/// </summary>
internal abstract class CardState
{
    private static readonly CardState Active = new ActiveCardState();
    private static readonly CardState Frozen = new FrozenCardState();
    private static readonly CardState Cancelled = new CancelledCardState();

    public abstract CardStatus Status { get; }

    /// <summary>Why a payment must be declined in this state, or <c>null</c> when payments are allowed.</summary>
    public virtual string? PaymentDeclineReason => null;

    public virtual CardStatus Freeze() => throw Invalid("freeze");

    public virtual CardStatus Unfreeze() => throw Invalid("unfreeze");

    public virtual CardStatus Cancel() => CardStatus.Cancelled;

    /// <summary>Limit and PIN changes are allowed unless the card is cancelled.</summary>
    public virtual void EnsureSettingsCanChange(string action)
    {
    }

    public static CardState For(CardStatus status) => status switch
    {
        CardStatus.Active => Active,
        CardStatus.Frozen => Frozen,
        _ => Cancelled,
    };

    protected InvalidCardStateException Invalid(string action) => new(Status, action);

    private sealed class ActiveCardState : CardState
    {
        public override CardStatus Status => CardStatus.Active;

        public override CardStatus Freeze() => CardStatus.Frozen;
    }

    /// <summary>Spec §11.1: "Card frozen? Payments rejected; account stays active."</summary>
    private sealed class FrozenCardState : CardState
    {
        public override CardStatus Status => CardStatus.Frozen;

        public override string? PaymentDeclineReason => "CARD_FROZEN";

        public override CardStatus Unfreeze() => CardStatus.Active;
    }

    private sealed class CancelledCardState : CardState
    {
        public override CardStatus Status => CardStatus.Cancelled;

        public override string? PaymentDeclineReason => "CARD_CANCELLED";

        public override CardStatus Cancel() => throw Invalid("cancel");

        public override void EnsureSettingsCanChange(string action) => throw Invalid(action);
    }
}
