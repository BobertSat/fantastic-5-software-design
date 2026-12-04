using EuroGlobe.Identity.Domain;

namespace EuroGlobe.Identity.Cards;

/// <summary>404</summary>
public sealed class CardNotFoundException(Guid cardId)
    : IdentityException("CARD_NOT_FOUND", $"Card {cardId} was not found.");

/// <summary>403: the card or account belongs to someone else.</summary>
public sealed class CardAccessDeniedException(string message)
    : IdentityException("FORBIDDEN", message);

/// <summary>409: the action is not allowed in the card's current state (State pattern), or the card just changed.</summary>
public sealed class InvalidCardStateException : IdentityException
{
    public InvalidCardStateException(CardStatus status, string action)
        : base("INVALID_CARD_STATE", $"Cannot {action} a card that is {status}.")
    {
    }

    private InvalidCardStateException(string message)
        : base("CARD_CHANGED", message)
    {
    }

    public static InvalidCardStateException ChangedMeanwhile() =>
        new("The card was changed by another request. Load it again and retry.");
}

/// <summary>
/// 422: a business rule failed: <c>KYC_NOT_VERIFIED</c>, <c>SCA_FAILED</c>, <c>ACCOUNT_NOT_ACTIVE</c>,
/// <c>CARD_HAS_NO_PIN</c>.
/// </summary>
public sealed class CardRuleViolationException(string code, string message) : IdentityException(code, message);
